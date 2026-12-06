// Attaches only to a WebView created by run.ps1 with a disposable profile.
const fs = require('fs');
const path = require('path');
const net = require('net');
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
        stage = 'login';
        await fill('Пароль', 'Pass123456!x');
        await click('Вход по логину или email');
        await wait(`document.querySelector('input[type="file"]')`);
        stage = 'file import';
        await fillSelector('#prototype-tags', 'old');
        await uploadFile(process.env.TEST_IMAGE);
        await wait(`document.querySelector('[role=status]')?.textContent.includes('файл сохранён локально')`);
        await wait(`document.querySelector('.meme img')`);
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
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
        const verifyArgs = mode => process.env.TEST_TLS_PIN ? [`--tls-${mode}`, process.env.TEST_TLS_PIN] : [`--${mode}`];
        const concurrent = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('change-ui'), { encoding: 'utf8', windowsHide: true });
        if (concurrent.status !== 0)
            throw new Error('Concurrent server change failed');
        stage = 'conflict choice';
        await wait(`[...document.querySelectorAll('button')].some(x=>x.textContent.trim()==='Оставить локальные')`, 400);
        await click('Оставить локальные');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Выбор сохранён локально')`);
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
        const verification = spawnSync(process.env.TEST_VERIFY_EXE, verifyArgs('verify-ui'), { encoding: 'utf8', windowsHide: true });
        if (verification.status !== 0)
            throw new Error('Server did not retain the offline UI edit and media');
        stage = 'GIF and video';
        await uploadFile(process.env.TEST_GIF);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-animation.gif') && x.querySelector('img')?.naturalWidth>0)`);
        await uploadFile(process.env.TEST_VIDEO);
        await wait(`[...document.querySelectorAll('.meme')].some(x=>x.textContent.includes('synthetic-video.mp4') && x.querySelector('video')?.readyState>=2)`);
        const played = await evaluate(`(async()=>{let v=[...document.querySelectorAll('.meme')].find(x=>x.textContent.includes('synthetic-video.mp4')).querySelector('video');v.muted=true;await v.play();await new Promise(r=>setTimeout(r,500));let ok=v.currentTime>0;v.pause();return ok})()`);
        if (!played)
            throw new Error('Video did not play');
        await click('Синхронизировать');
        await wait(`document.querySelector('[role=status]')?.textContent.includes('Тестовая синхронизация завершена')`);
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
        console.log('PASS: Windows UI offline conflict, reconnect sync, GIF decode and online/offline MP4 playback');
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
