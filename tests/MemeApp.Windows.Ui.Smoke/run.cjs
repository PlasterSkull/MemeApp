// Attaches only to a WebView created by run.ps1 with a disposable profile.
const fs = require('fs');
const path = require('path');
const net = require('net');
const crypto = require('crypto');
const { spawn, spawnSync } = require('child_process');
const ws = new WebSocket(process.env.TEST_WEBVIEW_WS);
let sequence = 0;
const pending = new Map();
let stage = 'connect';
let restartedServer;
ws.onmessage = event => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
        pending.get(message.id)(message);
        pending.delete(message.id);
    }
};
function call(method, params) {
    return new Promise(resolve => {
        const id = ++sequence;
        pending.set(id, resolve);
        ws.send(JSON.stringify({ id, method, params }));
    });
}
async function evaluate(expression) {
    const result = await call('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (result.result?.exceptionDetails)
        throw new Error('DOM execution failed');
    return result.result?.result?.value;
}
async function wait(expression, attempts = 120) {
    const result = await evaluate(`(async()=>{for(let i=0;i<${attempts};i++){if(${expression})return true;await new Promise(r=>setTimeout(r,100))}return false})()`);
    if (!result)
        throw new Error('UI timeout');
}
async function fill(label, value) {
    await fillSelector(`input[aria-label="${label}"]`, value);
}
async function fillSelector(rawSelector, value) {
    const selector = JSON.stringify(rawSelector);
    await evaluate(`(()=>{let e=document.querySelector(${selector});if(!e)throw Error('missing input');Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,${JSON.stringify(value)});e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}))})()`);
}
async function click(text) {
    await evaluate(`(()=>{let b=[...document.querySelectorAll('button')].find(x=>x.textContent.trim()===${JSON.stringify(text)});if(!b)throw Error('missing button');b.click()})()`);
}
async function uploadFile(filename) {
    const doc = await call('DOM.getDocument', { depth: -1 });
    const input = await call('DOM.querySelector', { nodeId: doc.result.root.nodeId, selector: 'input[type="file"]' });
    const result = await call('DOM.setFileInputFiles', { nodeId: input.result.nodeId, files: [filename] });
    if (result.error)
        throw new Error('File injection failed');
}
async function waitForServer() {
    for (let i = 0; i < 100; i++) {
        const connected = await new Promise(resolve => {
            const socket = net.createConnection(Number(process.env.TEST_SERVER_PORT), '127.0.0.1');
            socket.once('connect', () => { socket.destroy(); resolve(true); });
            socket.once('error', () => resolve(false));
        });
        if (connected)
            return;
        await new Promise(resolve => setTimeout(resolve, 100));
    }
    throw new Error('Restarted server did not start');
}
ws.onopen = async () => {
    try {
        stage = 'navigation';
        await wait(`document.querySelector('a[href="prototype"]')`);
        await evaluate(`document.querySelector('a[href="prototype"]').click()`);
        await wait(`document.querySelector('input[aria-label="Логин"]')`);
        if (process.env.TEST_TLS_PIN) {
            stage = 'select pinned TLS';
            await fill('TLS SHA-256', process.env.TEST_TLS_PIN);
            await click('Выбрать тестовый TLS');
            await wait(`document.querySelector('[role=status]')?.textContent.includes('Выбран тестовый TLS')`);
        }
        if (process.env.TEST_ACCOUNT_LINKS) {
            stage = 'account links';
            await require('./account-links.cjs')({ evaluate, wait, fill, click });
            return;
        }
        stage = 'registration';
        await fill('Логин', 'testworker');
        await fill('Email', 'testworker@example.test');
        await fill('Пароль', 'Pass123456!x');
        await click('Регистрация');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('регистрация создана')`);
        const filename = fs.readdirSync(process.env.TEST_MAILBOX).find(x => x.endsWith('.json'));
        const message = JSON.parse(fs.readFileSync(path.join(process.env.TEST_MAILBOX, filename), 'utf8'));
        stage = 'confirmation';
        await fill('User ID', message.userId);
        await fill('Код подтверждения', message.token);
        await click('Подтвердить');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Почта подтверждена')`);
        if (process.env.TEST_FIRST_USE_ONLY) {
            stage = 'first snapshot failure';
            // This database and trigger belong exclusively to this run. Fail at the
            // transaction's marker write, after authentication and snapshot download.
            const { DatabaseSync } = require('node:sqlite');
            const owner = process.env.TEST_TLS_PIN
                ? `127.0.0.1:35545:${process.env.TEST_TLS_PIN}/${message.userId}`
                : `127.0.0.1:35544/${message.userId}`;
            const accountDir = path.join(process.env.TEST_CLIENT_ROOT, 'memeapp-disposable-prototype',
                crypto.createHash('sha256').update(owner).digest('hex').toUpperCase());
            fs.mkdirSync(accountDir, { recursive: true });
            const dbPath = path.join(accountDir, 'replica.sqlite');
            const db = new DatabaseSync(dbPath);
            db.exec(`CREATE TABLE ReplicaState (Id INTEGER PRIMARY KEY CHECK (Id = 1), InitialSnapshotComplete INTEGER NOT NULL);
                CREATE TRIGGER test_fail_insert BEFORE INSERT ON ReplicaState BEGIN SELECT RAISE(ABORT, 'test fault'); END;`);
            db.close();
            await fill('Пароль', 'Pass123456!x');
            await click('Вход по логину или email');
            await wait(`document.querySelector('[role=status]')?.textContent.includes('Первичная загрузка не завершена')`);
            if (await evaluate(`!!document.querySelector('input[type="file"]')`))
                throw new Error('Incomplete library opened');
            const check = new DatabaseSync(dbPath);
            if (check.prepare('SELECT count(*) AS n FROM ReplicaState').get().n !== 0)
                throw new Error('Failed snapshot marked complete');
            check.exec('DROP TRIGGER test_fail_insert');
            check.close();
            stage = 'retry initial snapshot';
            await fill('Пароль', 'Pass123456!x');
            await click('Вход по логину или email');
            await wait(`document.querySelector('input[type="file"]')`);
            await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая библиотека открыта')`);
            await click('Закрыть библиотеку');
            await wait(`document.querySelector('input[aria-label="Логин"]')`);
            const fault = new DatabaseSync(dbPath);
            if (fault.prepare('SELECT InitialSnapshotComplete AS n FROM ReplicaState WHERE Id = 1').get()?.n !== 1)
                throw new Error('Retry did not persist completion');
            // UPSERT fires INSERT triggers even when the row already exists.
            fault.exec(`CREATE TRIGGER test_fail_insert BEFORE INSERT ON ReplicaState BEGIN SELECT RAISE(ABORT, 'test fault'); END;`);
            fault.close();
            stage = 'established replica after failed sync';
            await fill('Пароль', 'Pass123456!x');
            await click('Вход по логину или email');
            await wait(`document.querySelector('[role=status]')?.textContent.includes('Библиотека открыта локально; синхронизация не завершена')`);
            if (!await evaluate(`!!document.querySelector('input[type="file"]')`))
                throw new Error('Established replica was not opened');
            await fillSelector('#prototype-tags', 'after-failure');
            await uploadFile(process.env.TEST_IMAGE);
            await wait(`document.querySelector('.meme')?.textContent.includes('after-failure')`);
            const established = new DatabaseSync(dbPath);
            if (established.prepare('SELECT InitialSnapshotComplete AS n FROM ReplicaState WHERE Id = 1').get()?.n !== 1)
                throw new Error('Later failure invalidated completed replica');
            established.close();
            console.log('PASS: first snapshot failure refused, retry succeeded, established replica opened after later failure');
            return;
        }
        stage = 'login';
        await fill('Пароль', 'Pass123456!x');
        await click('Вход по логину или email');
        await wait(`document.querySelector('input[type="file"]')`);
        stage = 'file import';
        await fillSelector('#prototype-tags', 'old');
        await uploadFile(process.env.TEST_IMAGE);
        await wait(`document.querySelector('[role=status]')?.textContent.includes('файл сохранён локально')`);
        await wait(`document.querySelector('.meme img')`);
        if (process.env.TEST_JOURNAL_ONLY) {
            stage = 'journal recovery after reopening';
            const prototypeRoot = path.join(process.env.TEST_CLIENT_ROOT, 'memeapp-disposable-prototype');
            const accounts = fs.readdirSync(prototypeRoot, { withFileTypes: true }).filter(x => x.isDirectory());
            if (accounts.length !== 1 || !/^[0-9A-F]{64}$/.test(accounts[0].name))
                throw new Error('Unexpected isolated account root');
            const journalRoot = path.join(prototypeRoot, accounts[0].name, 'import-journal');
            const actual = fs.readdirSync(journalRoot);
            if (actual.length !== 1 || !fs.existsSync(path.join(journalRoot, actual[0], 'staged')))
                throw new Error('File import did not stage to the journal');
            await click('Закрыть библиотеку');
            await wait(`document.querySelector('input[aria-label="Логин"]')`);
            const stagedId = crypto.randomUUID().replaceAll('-', '');
            const partialId = crypto.randomUUID().replaceAll('-', '');
            for (const [id, name, complete] of [[stagedId, 'recovery-test.png', true], [partialId, 'partial-test.png', false]]) {
                const dir = path.join(journalRoot, id);
                fs.mkdirSync(dir);
                const intent = { SourceKind: 'file', DisplayName: name,
                    Metadata: { version: '1', itemId: crypto.randomUUID().replaceAll('-', ''), contentType: 'image/png', tags: '["recovery-tag"]' } };
                fs.writeFileSync(path.join(dir, 'intent.json'), JSON.stringify(intent), { flag: 'wx' });
                fs.writeFileSync(path.join(dir, 'content.stage'), complete ? fs.readFileSync(process.env.TEST_IMAGE) : Buffer.from([1, 2]), { flag: 'wx' });
                if (complete) fs.writeFileSync(path.join(dir, 'staged'), '', { flag: 'wx' });
            }
            await fill('Пароль', 'Pass123456!x');
            await click('Вход по логину или email');
            await wait(`document.querySelector('input[type="file"]')`);
            await wait(`[...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('synthetic.png') && x.textContent.includes('импортирован (подтверждено локальной квитанцией)') && !x.querySelector('button'))`);
            await wait(`[...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('partial-test.png') && x.textContent.includes('неполная') && !x.querySelector('button'))`);
            await wait(`[...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('recovery-test.png') && x.textContent.includes('полная копия') && x.querySelector('button') && !x.querySelector('button').disabled)`);
            {
                const mediaRoot = path.join(prototypeRoot, accounts[0].name, 'media');
                const before = fs.readdirSync(mediaRoot).filter(x => x.startsWith('.incoming-')).length;
                await evaluate(`(()=>{let e=[...document.querySelectorAll('.journal-entry')].find(x=>x.textContent.includes('recovery-test.png'));e.querySelector('button').click()})()`);
                for (let j = 0; j < 100 && fs.readdirSync(mediaRoot).filter(x => x.startsWith('.incoming-')).length <= before; j++)
                    await new Promise(resolve => setTimeout(resolve, 100));
                if (fs.readdirSync(mediaRoot).filter(x => x.startsWith('.incoming-')).length <= before)
                    throw new Error('Recovery did not run');
                await wait(`[...document.querySelectorAll('.meme')].filter(x=>x.textContent.includes('recovery-test.png')).length === 1`);
                await wait(`document.querySelector('[role=status]')?.textContent.includes('Запись импорта восстановлена') && [...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('recovery-test.png') && x.textContent.includes('импортирован (подтверждено локальной квитанцией)') && !x.querySelector('button'))`);
            }
            // Completed entries deliberately no longer expose a replay button. Reopen
            // the same replica and verify receipt-backed status and no duplicate item.
            await click('Закрыть библиотеку');
            await wait(`document.querySelector('input[aria-label="Логин"]')`);
            await fill('Пароль', 'Pass123456!x');
            await click('Вход по логину или email');
            await wait(`document.querySelector('input[type="file"]')`);
            await wait(`[...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('recovery-test.png') && x.textContent.includes('импортирован (подтверждено локальной квитанцией)') && !x.querySelector('button'))`);
            await wait(`[...document.querySelectorAll('.meme')].filter(x=>x.textContent.includes('recovery-test.png')).length === 1`);
            await wait(`[...document.querySelectorAll('.journal-entry')].some(x=>x.textContent.includes('partial-test.png') && x.textContent.includes('неполная') && !x.querySelector('button'))`);
            const { DatabaseSync } = require('node:sqlite');
            const db = new DatabaseSync(path.join(prototypeRoot, accounts[0].name, 'replica.sqlite'), { readOnly: true });
            try {
                const uuid = s => `${s.slice(0, 8)}-${s.slice(8, 12)}-${s.slice(12, 16)}-${s.slice(16, 20)}-${s.slice(20)}`;
                const itemId = JSON.parse(fs.readFileSync(path.join(journalRoot, stagedId, 'intent.json'), 'utf8')).Metadata.itemId;
                if (db.prepare('SELECT count(*) AS n FROM ReplicaImportReceipts WHERE ImportId = ? AND ItemId = ?').get(uuid(stagedId), uuid(itemId)).n !== 1 ||
                    db.prepare('SELECT count(*) AS n FROM ReplicaItems WHERE Id = ?').get(uuid(itemId)).n !== 1)
                    throw new Error('Recovery receipt or item missing or duplicated');
            } finally { db.close(); }
            if (!fs.readFileSync(path.join(journalRoot, partialId, 'content.stage')).equals(Buffer.from([1, 2])) ||
                !fs.readFileSync(path.join(journalRoot, stagedId, 'content.stage')).equals(fs.readFileSync(process.env.TEST_IMAGE)))
                throw new Error('Journal artifacts changed');
            console.log('PASS: isolated Windows journal file import and recovery');
            return;
        }
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
        const verifyArgs = mode => process.env.TEST_TLS_PIN ? [`--tls-${mode}`, process.env.TEST_TLS_PIN] : [`--${mode}`];
        stage = 'offline edit';
        process.kill(Number(process.env.TEST_SERVER_PID));
        await click('Изменить теги');
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'offline-tag');
        await click('Сохранить');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Теги сохранены локально')`);
        await wait(`document.querySelector('.meme')?.textContent.includes('offline-tag')`);
        stage = 'reconnect and sync';
        await new Promise(resolve => setTimeout(resolve, 1000));
        restartedServer = spawn(process.env.TEST_SERVER_EXE,
            [process.env.TEST_SERVER_MODE, '--root', process.env.TEST_SERVER_ROOT],
            { windowsHide: true, stdio: 'ignore' });
        await waitForServer();
        const concurrent = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('change-ui'), { encoding: 'utf8', windowsHide: true });
        if (concurrent.status !== 0)
            throw new Error('Concurrent server change failed');
        stage = 'conflict choice';
        await wait(`[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Оставить локальные')`, 400);
        await click('Изменить теги');
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'offline-tag,after-conflict');
        await click('Сохранить');
        await wait(`[...document.querySelectorAll('section')].some(x=>x.textContent.includes('Конфликт тегов:') && x.textContent.includes('after-conflict'))`);
        await click('Оставить локальные');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Выбор сохранён локально')`);
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
        const verification = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('verify-ui'), { encoding: 'utf8', windowsHide: true });
        if (verification.status !== 0)
            throw new Error('Server did not retain the offline UI edit and media');
        stage = 'stale edit after remote sync';
        await click('Изменить теги');
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'offline-tag,after-conflict,pending-edit');
        const remoteChange = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('change-ui'), { encoding: 'utf8', windowsHide: true });
        if (remoteChange.status !== 0)
            throw new Error('Remote tag change failed');
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
        await wait(`document.querySelector('.meme')?.textContent.includes('remote-tag')`);
        await click('Сохранить');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Теги изменились во время редактирования')`);
        const preserved = await evaluate(`document.querySelector('input[aria-label="Новые теги"]')?.value === 'offline-tag,after-conflict,pending-edit' && document.querySelector('.meme')?.textContent.includes('remote-tag')`);
        if (!preserved)
            throw new Error('Stale save lost pending input or synced tags');
        await click('Отмена');
        stage = 'GIF and video';
        await fillSelector('#prototype-tags', 'gif-original-tag');
        await uploadFile(process.env.TEST_GIF);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-animation.gif') && x.querySelector('img')?.naturalWidth>0)`);
        await uploadFile(process.env.TEST_VIDEO);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-video.mp4') && x.querySelector('video')?.readyState>=2)`, 400);
        const streamed = await evaluate(`[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video').getAttribute('src').startsWith('/__meme_media/')`);
        if (!streamed)
            throw new Error('Video is not served from the local media provider');
        const rangeOk = await evaluate(`(async()=>{let u=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video').getAttribute('src');let r=await fetch(u,{headers:{Range:'bytes=0-15'},cache:'no-store'});return r.status===206&&(await r.arrayBuffer()).byteLength===16&&r.headers.get('content-range')?.startsWith('bytes 0-15/')})()`);
        if (!rangeOk)
            throw new Error('Local media byte-range response failed');
        const rangeEdges = await evaluate(`(async()=>{let u=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video').getAttribute('src');let a=await fetch(u,{headers:{Range:'bytes=-10'},cache:'no-store'});let b=await fetch(u,{headers:{Range:'bytes=999999999-1000000000'},cache:'no-store'});let c=await fetch(u,{headers:{Range:'bytes=0-1,4-5'},cache:'no-store'});return a.status===206&&(await a.arrayBuffer()).byteLength===10&&b.status===416&&c.status===416})()`);
        if (!rangeEdges)
            throw new Error('Local media range edge cases failed');
        const denied = await evaluate(`(async()=>{let u=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video').getAttribute('src');let bad=u.replace(/__meme_media\\/[^/]+\\//,'__meme_media/'+('0'.repeat(64))+'/');try{return !(await fetch(bad,{cache:'no-store'})).ok}catch{return true}})()`);
        if (!denied)
            throw new Error('Unregistered media path was not denied');
        const played = await evaluate(`(async()=>{let v=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video');v.muted=true;v.currentTime=0.5;await new Promise(r=>{v.addEventListener('seeked',r,{once:true});setTimeout(r,3000)});let sought=v.currentTime>=0.4;await v.play();await new Promise(r=>setTimeout(r,200));let ok=sought&&v.currentTime>0;v.pause();return ok})()`);
        if (!played)
            throw new Error('Video did not play');
        await click('Синхронизировать');
        await wait(`(()=>{let s=[...document.querySelectorAll('button')].find(x=>x.textContent.trim()==='Синхронизировать');let a=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4'));return s?.disabled && a && ![...a.querySelectorAll('button')].find(x=>x.textContent.trim()==='Изменить теги')?.disabled})()`);
        await evaluate(`(()=>{let a=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4'));[...a.querySelectorAll('button')].find(x=>x.textContent.trim()==='Изменить теги').click()})()`);
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'during-upload');
        await click('Сохранить');
        await wait(`document.querySelector('.meme') && [...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-video.mp4') && x.textContent.includes('during-upload'))`);
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`, 400);
        await click('Синхронизировать');
        await new Promise(resolve => setTimeout(resolve, 300));
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`, 400);
        const mediaVerification = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('verify-media-ui'), { encoding: 'utf8', windowsHide: true });
        if (mediaVerification.status !== 0)
            throw new Error('GIF or video was not uploaded');
        stage = 'offline GIF and video';
        restartedServer.kill();
        await click('Изменить теги');
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'offline-again');
        await click('Сохранить');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Теги сохранены локально')`);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-animation.gif') && x.querySelector('img')?.naturalWidth>0)`);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-video.mp4') && x.querySelector('video')?.readyState>=2)`);
        const offlinePlayed = await evaluate(`(async()=>{let v=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video');v.muted=true;await v.play();await new Promise(r=>setTimeout(r,500));let ok=v.currentTime>0;v.pause();return ok})()`);
        if (!offlinePlayed)
            throw new Error('Offline video did not play');
        stage = 'missing local original';
        // Move only the generated GIF within this run's isolated root; retain its bytes.
        const digest = crypto.createHash('sha256').update(fs.readFileSync(process.env.TEST_GIF)).digest('hex');
        const prototypeRoot = path.join(process.env.TEST_CLIENT_ROOT, 'memeapp-disposable-prototype');
        const accounts = fs.readdirSync(prototypeRoot, { withFileTypes: true }).filter(x => x.isDirectory());
        if (accounts.length !== 1 || !/^[0-9A-F]{64}$/.test(accounts[0].name))
            throw new Error('Unexpected isolated account root');
        const missing = path.join(prototypeRoot, accounts[0].name, 'media', digest);
        if (!fs.existsSync(missing) || !fs.readFileSync(missing).equals(fs.readFileSync(process.env.TEST_GIF)))
            throw new Error('Synthetic local original not found');
        fs.renameSync(missing, missing + '.synthetic-test-missing');
        // An unrelated edit forces a fresh gallery projection while the server is stopped.
        await evaluate(`(()=>{let a=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4'));[...a.querySelectorAll('button')].find(x=>x.textContent.trim()==='Изменить теги').click()})()`);
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'video-still-editable');
        await click('Сохранить');
        stage = 'missing placeholder and original tags';
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-animation.gif') && x.textContent.includes('Оригинал недоступен') && x.textContent.includes('gif-original-tag'))`);
        stage = 'unaffected video after refresh';
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-video.mp4') && x.textContent.includes('video-still-editable') && x.querySelector('video')?.readyState>=2)`);
        stage = 'edit missing item';
        await evaluate(`(()=>{let a=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-animation.gif'));[...a.querySelectorAll('button')].find(x=>x.textContent.trim()==='Изменить теги').click()})()`);
        await wait(`document.querySelector('input[aria-label="Новые теги"]')`);
        await fill('Новые теги', 'missing-tag-edited');
        await click('Сохранить');
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-animation.gif') && x.textContent.includes('Оригинал недоступен') && x.textContent.includes('missing-tag-edited'))`);
        if (fs.existsSync(missing))
            throw new Error('Missing local original unexpectedly recreated');
        const savedUrl = await evaluate(`[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video').getAttribute('src')`);
        await click('Закрыть библиотеку');
        await wait(`document.querySelector('input[aria-label="Логин"]')`);
        const closedDenied = await evaluate(`(async()=>{try{return !(await fetch(${JSON.stringify(savedUrl)},{cache:'no-store'})).ok}catch{return true}})()`);
        if (!closedDenied)
            throw new Error('Closed account media remains accessible');
        console.log('PASS: Windows UI offline conflict, reconnect sync, GIF decode, MP4 playback and missing original isolation/edit');
    }
    catch (error) {
        console.error(`FAIL: ${stage}: ${error.message}`);
        process.exitCode = 1;
    }
    finally {
        if (restartedServer && !restartedServer.killed)
            restartedServer.kill();
        ws.close();
    }
};
