// Uses only the disposable server's mailbox. Links are synthesized and never opened.
const fs = require('fs');
const path = require('path');

module.exports = async ({ evaluate, wait, fill, click }) => {
    const status = text => `document.querySelector('[role=status]')?.textContent.includes(${JSON.stringify(text)})`;
    const value = label => `document.querySelector(${JSON.stringify(`input[aria-label="${label}"]`)})?.value`;
    const mailbox = () => fs.existsSync(process.env.TEST_MAILBOX)
        ? fs.readdirSync(process.env.TEST_MAILBOX).filter(x => x.endsWith('.json')) : [];
    async function nextMessage(previous) {
        for (let i = 0; i < 100; i++) {
            const name = mailbox().find(x => !previous.includes(x));
            if (name) return JSON.parse(fs.readFileSync(path.join(process.env.TEST_MAILBOX, name), 'utf8'));
            await new Promise(resolve => setTimeout(resolve, 100));
        }
        throw new Error('Disposable mailbox message missing');
    }
    async function readLink(link, valid, message) {
        const url = await evaluate('location.href');
        await fill('Ссылка из письма', link);
        // Filling is equivalent to pasting text; it must not navigate or parse automatically.
        if (!await evaluate(`location.href === ${JSON.stringify(url)} && ${value('Ссылка из письма')} === ${JSON.stringify(link)}`))
            throw new Error('Link input navigated or changed before explicit read');
        await click('Прочитать ссылку без отправки');
        await wait(status(valid ? 'Ссылка прочитана' : 'Неверный формат ссылки'));
        const expected = valid
            ? `${value('User ID')} === ${JSON.stringify(message.userId)} && ${value('Код подтверждения')} === ${JSON.stringify(message.token)}`
            : `${value('User ID')} === '' && ${value('Код подтверждения')} === ''`;
        if (!await evaluate(`location.href === ${JSON.stringify(url)} && ${value('Ссылка из письма')} === '' && ${expected}`))
            throw new Error('Link read navigated or left incorrect fields');
    }
    const link = (message, kind) => `https://example.test/${kind}#userId=${encodeURIComponent(message.userId)}&token=${encodeURIComponent(message.token)}`;

    await fill('Логин', 'testworker');
    await fill('Email', 'testworker@example.test');
    await fill('Пароль', 'Pass123456!x');
    const before = mailbox();
    await click('Регистрация');
    await wait(status('регистрация создана'));
    const confirmation = await nextMessage(before);
    await readLink(link(confirmation, 'confirm'), true, confirmation);
    for (const invalid of ['http://example.test/#userId=x&token=y', 'https://example.test/#userId=x', 'not a link'])
        await readLink(invalid, false);
    await readLink(link(confirmation, 'confirm'), true, confirmation);
    // Login is rejected until the user explicitly confirms.
    await fill('Пароль', 'Pass123456!x');
    await click('Вход по логину или email');
    await wait(status('Вход отклонён'));
    await click('Подтвердить');
    await wait(status('Почта подтверждена'));

    const beforeReset = mailbox();
    await click('Запросить сброс');
    await wait(status('Если аккаунт подтверждён'));
    const reset = await nextMessage(beforeReset);
    await readLink(link(reset, 'reset'), true, reset);
    await readLink('https://example.test/#userId=x&token=y&token=z', false);
    await readLink(link(reset, 'reset'), true, reset);
    await fill('Пароль', 'NewPass12345!x');
    await click('Вход по логину или email');
    await wait(status('Вход отклонён'));
    await fill('Пароль', 'NewPass12345!x');
    await click('Установить указанный пароль');
    await wait(status('Пароль изменён'));
    await fill('Пароль', 'Pass123456!x');
    await click('Вход по логину или email');
    await wait(status('Вход отклонён'));
    await fill('Пароль', 'NewPass12345!x');
    await click('Вход по логину или email');
    await wait(`document.querySelector('input[type="file"]')`);
    console.log('PASS: isolated Windows UI synthetic confirmation and reset links');
};
