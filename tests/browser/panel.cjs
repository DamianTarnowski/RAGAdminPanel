'use strict'

const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const path = require('node:path')
const { chromium, firefox, webkit } = require('playwright')
const { default: AxeBuilder } = require('@axe-core/playwright')

const origin = new URL(process.env.RAG_TEST_URL || 'about:blank')
const tenant = process.env.RAG_TEST_TENANT
const [tag = 'panel', engine = 'chromium'] = process.argv.slice(2)
assert.match(tag, /^[a-z0-9-]+$/)
assert.ok(process.env.RAG_TEST_DISPOSABLE === '1' && tenant &&
    ['localhost', '127.0.0.1', '[::1]'].includes(origin.hostname),
    'Wybierz osobną, pustą organizację w lokalnej bazie testowej.')
const out = process.env.RAG_TEST_RESULTS || path.resolve(__dirname, '../../artifacts/panel')
const shots = process.env.RAG_TEST_SHOTS
const readings = [
    ['Poziom rzeki · poniedziałek', 'Barometr nad rzeką wskazał 1008 hPa. Rano było pochmurno. ' +
        'Wieczorem wiatr zmienił kierunek na północny. '.repeat(29) +
        'Deszczomierz wskazał siedem milimetrów.'],
    ['Notatki o ptakach', 'Na brzegu pojawił się zimorodek. Zawisł nad wodą i usiadł na gałęzi wierzby.'],
    ['Szkic brzegu', 'Zatoka jest płytka. Brzeg porastają trzciny i tatarak.']
]

async function scenario(browser) {
    const context = await browser.newContext({ locale: 'pl-PL', viewport: { width: 1440, height: 980 } })
    const errors = [], external = [], issues = []
    const page = await context.newPage()
    page.setDefaultTimeout(25000)
    page.on('pageerror', err => errors.push(err.name))
    await context.route('**/*', route => {
        const url = new URL(route.request().url())
        if (url.origin === origin.origin || url.protocol === 'blob:') return route.continue()
        external.push(url.origin)
        return route.abort()
    })

    const button = name => page.getByRole('button', { name, exact: true })
    const click = name => button(name).click()
    const heading = name => page.getByRole('heading', { name, exact: true }).waitFor()
    const link = name => page.getByRole('link', { name, exact: true }).first().click()
    const select = page.locator('#organization')

    async function inspect(label, width) {
        await page.setViewportSize({ width, height: width < 500 ? 844 : 960 })
        await page.evaluate(async () => { window.scrollTo(0, 0); await document.fonts.ready })
        const audit = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)
        const codes = audit.violations.map(v => v.id)
        issues.push(...audit.violations.map(v => [label, width, v.id, v.nodes.map(n => [n.target, n.failureSummary])]))
        if (overflow > 0) issues.push([label, width, 'overflow', overflow])
        console.log('verified view', label, width, overflow, codes.join(','))
        if (shots && !label.startsWith('settings-')) await page.screenshot({path: path.join(shots, tag + '-' + label + '-' + width + '.png'),
            fullPage: true, animations: 'disabled'})
    }

    try {
        await page.goto(origin.href)
        await heading('Biblioteka wiedzy')
        const previous = await select.inputValue()
        assert.notEqual(previous, tenant)
        const previousView = await page.locator('main').elementHandle()
        await select.selectOption(tenant)
        await previousView.waitForElementState('hidden')
        await page.getByText('Pierwszy dokument', { exact: true }).waitFor()
        assert.equal(await select.inputValue(), tenant)
        assert.equal(await page.locator('.ra-document').count(), 0)
        const ids = []
        for (const [index, [title, body]] of readings.entries()) {
            await click('Dodaj notatkę')
            await page.locator('#draft-title:focus').waitFor()
            await page.locator('#draft-title').fill(title)
            await page.locator('#draft-text').fill(body)
            if (index === 0) await page.locator('input[type=checkbox]').first().check()
            await click('Zapisz w bibliotece')
            await page.getByText('Zapisano notatkę.', { exact: true }).waitFor()
            await page.locator('.ra-reading h3').filter({ hasText: title }).waitFor()
            ids.push(await page.locator('.document-id').textContent())
        }
        assert.equal(new Set(ids).size, 3)
        await page.getByRole('searchbox').fill('deszczomierz')
        await page.getByRole('searchbox').press('Enter')
        await page.getByText('Wyświetlone dokumenty · 1', {exact: true}).waitFor()
        await page.locator('input[type=search]:focus').waitFor()
        await page.locator('.ra-snippet').filter({hasText: 'Deszczomierz'}).waitFor()
        await click('Wyczyść')
        await page.getByText('Wyświetlone dokumenty · 3', {exact: true}).waitFor()
        await inspect('sources', 1440)
        await inspect('sources', 320)
        await page.setViewportSize({ width: 1400, height: 960 })

        await link('Dokumenty')
        await heading('Dokumenty')
        const file = page.locator('#documents-input')
        await file.setInputFiles({ name: 'dziennik.md', mimeType: 'text/markdown', buffer: Buffer.from(readings[0][1]) })
        await click('Porównaj podział')
        await page.locator('.ra-comparison').waitFor()
        await inspect('compare', 1360)
        await inspect('compare', 390)
        await page.setViewportSize({ width: 1400, height: 960 })
        await click('Fragmenty dokumentu ' + readings[0][0])
        await button('Podgląd').first().click()
        const quote = await page.locator('.ra-excerpt mark').textContent()
        assert.ok(quote.length > 10 && readings[0][1].includes(quote))
        await page.locator('.mud-dialog').getByRole('button', {name:'Zamknij', exact:true}).last().click()
        await page.locator('.ra-excerpt').waitFor({state:'detached'})

        await link('Ocena wyszukiwania')
        await heading('Ocena wyszukiwania')
        await page.locator('.ra-skip').focus()
        await page.keyboard.press('Enter')
        await page.locator('#content:focus').waitFor()
        assert.equal(new URL(page.url()).pathname, '/evaluation')
        await page.getByLabel('Zbiór', { exact: true }).selectOption({label:'Pytania z pliku JSONL'})
        const questions = [['barometr', ids[0]], ['zimorodek', ids[1]], ['zatoka', ids[2]], ['zimorodek', ids[0]]]
        const data = questions.map(([query, id]) => JSON.stringify({ query, expected_document_ids: [id] })).join('\n')
        await page.locator('input[type=file]').setInputFiles({
            name: 'pytania.jsonl', mimeType: 'application/jsonl', buffer: Buffer.from(data)
        })
        await page.getByText('Wczytane pytania · 4', { exact: true }).waitFor()
        await click('Uruchom pomiar')
        await button('Pobierz wyniki JSON').waitFor()
        await inspect('measured', 1440)
        await inspect('measured', 390)
        const downloaded = page.waitForEvent('download')
        await click('Pobierz wyniki JSON')
        const document = await downloaded
        const destination = path.join(out, 'retrieval.json')
        await document.saveAs(destination)
        const report = JSON.parse(await fs.readFile(destination, 'utf8'))
        assert.equal(report.count, 4)
        assert.equal(report['hit@5'], 0.75)
        assert.equal(report['mrr@10'], 0.75)
        assert.equal(report['recall@10'], 0.75)
        assert.equal(report.cases.length, 4)
        assert.equal(report.cases[0].retrieved_document_ids[0], ids[0])
        await select.selectOption(previous)
        await button('Pobierz wyniki JSON').waitFor({ state: 'detached' })
        await select.selectOption(tenant)
        await button('Pobierz wyniki JSON').waitFor()
        // Use the same disposable tenant. No model or connection test is invoked.
        await page.setViewportSize({ width: 1440, height: 980 })
        await link('Graf wiedzy')
        await heading('Neo4j jest wyłączony')
        const summary = page.locator('.graph-setup summary')
        await summary.focus()
        await page.keyboard.press('Enter')
        await page.locator('.graph-setup details[open]').waitFor()
        assert.equal(await page.locator('.graph-setup dt').count(), 3)
        await inspect('graph-setup', 320)
        await page.locator('.graph-setup a[href^="/settings"]').click()
        await heading('Ustawienia RAG')
        const sections = page.getByRole('navigation', { name: 'Sekcje ustawień' })
        for (const [label, name] of [
            ['Baza danych', 'baza'], ['Czat', 'czat'], ['Wektory', 'wektory'], ['Ranking', 'ranking']
        ]) {
            const item = sections.getByRole('link', { name: label, exact: true })
            if (name !== 'baza') {
                await item.focus()
                await page.keyboard.press('Enter')
            }
            await page.getByRole('region', { name: label, exact: true }).waitFor()
            assert.equal(await item.getAttribute('aria-current'), 'page')
            await inspect('settings-' + name, 320)
            await inspect('settings-' + name, 1440)
        }

        const slider = page.getByRole('slider', { name: /Waga podobieństwa/ })
        assert.equal(Number(await slider.inputValue()), 0.7)
        await slider.press('ArrowLeft')
        await page.getByText('65%', { exact: true }).waitFor()
        await page.goBack()
        await page.getByRole('region', { name: 'Wektory' }).waitFor()
        await page.goForward()
        await page.getByText('65%', { exact: true }).waitFor()
        assert.equal(await select.inputValue(), tenant)
        await click('Zapisz ustawienia')
        await page.getByText('Zapisano ustawienia organizacji.', { exact: true }).waitFor()
        const edited = await page.locator('main').elementHandle()
        await select.selectOption(previous)
        await edited.waitForElementState('hidden')
        const other = await page.locator('main').elementHandle()
        assert.equal(await select.inputValue(), previous)
        await select.selectOption(tenant)
        await other.waitForElementState('hidden')
        await page.getByText('65%', { exact: true }).waitFor()
        assert.equal(Number(await slider.inputValue()), 0.65)

        assert.deepEqual(errors, [])
        assert.deepEqual(external, [])
        assert.deepEqual(issues.map(item => item.slice(0, 3)), [])
        console.log('verified', engine, 'library, comparison, quotation, four questions, export and saved preferences')
    } finally {
        await fs.writeFile(path.join(out, 'audit.json'), JSON.stringify({issues, errors, external: external.length}))
        await context.close()
    }
}

async function main() {
    await fs.mkdir(out, { recursive: true })
    const browser = await ({ chromium, firefox, webkit })[engine].launch({ headless: true })
    try { await scenario(browser) }
    finally { await browser.close() }
}

main().catch(error => {
    console.error(error)
    process.exitCode = 1
})
