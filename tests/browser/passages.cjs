'use strict'

const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const { chromium, firefox, webkit } = require('playwright')
const { default: AxeBuilder } = require('@axe-core/playwright')
const { serve } = require('./serve.cjs')

async function run(browser, url, name) {
    const context = await browser.newContext({ viewport: { width: 1440, height: 920 }, locale: 'pl-PL' })
    const page = await context.newPage()
    page.setDefaultTimeout(20000)
    const requests = [], errors = []
    page.on('pageerror', err => errors.push(err.message))
    await context.route('**/*', route => {
        const request = route.request()
        const address = new URL(request.url())
        if ((address.origin === url && request.method() === 'GET') || address.protocol === 'blob:')
            return route.continue()
        requests.push([request.method(), address.origin])
        return route.abort()
    })

    const button = text => page.getByRole('button', { name: text, exact: true })
    const click = text => button(text).click()
    const source = page.locator('#source')
    const excerpt = page.locator('.excerpt')
    const focus = page.locator('nav [aria-current=step]')
    const choose = (file, data) => page.locator('#file').setInputFiles({
        name: file, mimeType: 'text/plain', buffer: typeof data === 'string' ? Buffer.from(data) : data
    })

    let samples = 0, layouts = 0, snapshots = 0
    async function visibleRange() {
        const selected = await page.locator('#selected-text').textContent()
        const shown = await excerpt.textContent()
        assert.equal(shown, selected)
        const span = (await page.locator('#range').textContent()).replace(/\s/g, '').split('–').map(Number)
        assert.equal((await source.textContent()).slice(...span), shown)
        return shown
    }
    async function inspect(width) {
        await page.setViewportSize({ width, height: width < 500 ? 844 : 920 })
        await page.evaluate(() => document.fonts.ready)
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
            'Wyjście poza ekran przy ' + width + ' px')
        const report = await new AxeBuilder({ page })
            .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze()
        assert.deepEqual(report.violations.map(v => [v.id, v.nodes.map(n => [n.target, n.failureSummary])]), [])
        snapshots++
    }
    async function exported(expected, language = 'en') {
        const downloading = page.waitForEvent('download')
        await click(language === 'pl' ? 'Pobierz JSON' : 'Download JSON')
        const file = await downloading
        assert.equal(file.suggestedFilename(), 'passages.json')
        const data = JSON.parse(await fs.readFile(await file.path(), 'utf8'))
        await file.delete()
        assert.equal(data.unit, 'UTF-16')
        assert.equal(data.end, 'exclusive')
        assert.equal(data.source, expected)
        assert.equal(data.maximum, Number(await page.locator('#limit').inputValue()))
        assert.equal(data.overlap, Number(await page.locator('#overlap').inputValue()))
        const elements = new Intl.Segmenter('pl', { granularity: 'grapheme' })
        const boundaries = new Set([expected.length])
        for (const part of elements.segment(expected)) boundaries.add(part.index)
        let end = 0, rebuilt = ''
        for (const p of data.passages) {
            assert.equal(p.start + p.overlap, end)
            assert.ok(p.overlap >= 0 && p.overlap <= data.overlap)
            assert.ok(p.end > end && p.end <= expected.length)
            assert.equal(p.newUnits, p.end - end)
            assert.ok(p.text.length <= data.maximum)
            assert.ok(boundaries.has(p.start) && boundaries.has(p.end))
            assert.equal(p.text, expected.slice(p.start, p.end))
            rebuilt += p.text.slice(p.overlap)
            end = p.end
            samples++
        }
        assert.equal(rebuilt, expected)
        assert.equal(data.passages[Number(await focus.textContent()) - 1].text, await visibleRange())
        layouts++
        return data
    }

    try {
        await page.goto(url)
        await page.getByRole('heading', { name: 'Podział tekstu', exact: true }).waitFor()
        const original = await source.textContent()
        assert.equal(await focus.textContent(), '2')
        for (const width of [1440, 980, 820, 390, 320]) await inspect(width)
        await page.setViewportSize({ width: 1280, height: 880 })
        const first = await exported(original, 'pl')
        assert.equal(first.preferBoundaries, true)
        await button('Poprzedni fragment').focus()
        await page.keyboard.press('Enter')
        await page.locator('nav [aria-current=step]').filter({ hasText: /^1$/ }).waitFor()
        assert.equal(await visibleRange(), first.passages[0].text)
        assert.ok(await button('Poprzedni fragment').isDisabled())
        assert.equal(await page.evaluate(() => document.activeElement.getAttribute('aria-label')), 'Poprzedni fragment')
        await click('Fragment 3')
        assert.equal(await visibleRange(), first.passages[2].text)
        await click('Następny fragment')
        assert.equal(await visibleRange(), first.passages[3].text)
        await click('Edytuj tekst')
        await click('EN')
        await page.getByRole('heading', { name: 'Text passages' }).waitFor()
        await click('Cancel')
        await page.locator('#edit-source:focus').waitFor()
        assert.ok((await source.textContent()).includes('At dawn'))
        assert.equal(await page.locator('html').getAttribute('lang'), 'en')
        await page.setViewportSize({ width: 320, height: 844 })
        await page.setViewportSize({ width: 1440, height: 920 })
        await page.waitForFunction(() => {
            const source = document.querySelector('#source').getBoundingClientRect()
            const choice = document.querySelector('#selected-text').getBoundingClientRect()
            return choice.top >= source.top - 1 && choice.bottom <= source.bottom + 1
        })
        await click('Fixed length')
        const fixed = await exported(await source.textContent())
        assert.equal(fixed.preferBoundaries, false)
        await page.locator('#limit').press('Home')
        await page.locator('#overlap').press('End')
        const small = await exported(await source.textContent())
        assert.ok(small.passages.length > 10)
        assert.equal(small.maximum, 32)
        assert.equal(small.overlap, 16)
        await page.locator('#jump').press('End')
        assert.equal(await visibleRange(), small.passages.at(-1).text)
        await page.locator('#jump').press('Home')
        assert.equal(await visibleRange(), small.passages[0].text)
        await page.locator('#overlap').press('Home')
        assert.equal((await exported(await source.textContent())).overlap, 0)
        await inspect(320)

        await click('Edit text')
        await page.locator('#draft').fill('   ')
        assert.ok(await button('Apply').isDisabled())
        assert.ok(await button('Download JSON').isDisabled())
        await page.locator('#draft').press('Escape')
        await page.locator('#edit-source:focus').waitFor()
        await source.waitFor()
        await click('Edit text')
        const pasted = ('Słońce nad rzeką.\n\nJeż. A\u0301 i łódź.  ').repeat(9)
        await page.locator('#draft').fill(pasted)
        await page.locator('#draft').press('Control+Enter')
        await page.locator('#edit-source:focus').waitFor()
        await exported(pasted)
        await click('Sentences')
        await exported(pasted)
        await click('PL')
        assert.equal(await source.textContent(), pasted)
        await click('EN')

        const external = ('Żurawie\r\n\r\n' + 'światło '.repeat(5) + '\u{1f1f5}\u{1f1f1} ' +
            '\u{1f469}\u200d\u{1f4bb} <strong>Dosłownie</strong>.\r\n').repeat(8)
        await choose('notes.md', external)
        await page.getByText('notes.md', { exact: true }).waitFor()
        assert.equal(await source.locator('strong').count(), 0)
        await exported(external)
        await inspect(390)
        await choose('empty.txt', Buffer.alloc(0))
        await page.getByRole('alert').waitFor()
        assert.equal(await source.textContent(), external)
        await choose('invalid.txt', Buffer.from([255, 255, 254, 161]))
        await page.getByRole('alert').filter({ hasText: 'UTF-8' }).waitFor()
        assert.equal(await source.textContent(), external)
        for (const bad of [[239, 187, 191, 65, 196], [255, 254, 65]]) {
            await choose('broken.txt', Buffer.from(bad))
            await page.locator('#file:focus').waitFor()
            await page.getByRole('alert').filter({ hasText: 'UTF-8' }).waitFor()
            assert.equal(await source.textContent(), external)
        }
        await choose('notes.md', Buffer.from([239, 187, 191, 79, 75, 46]))
        await focus.filter({ hasText: /^1$/ }).waitFor()
        assert.equal((await exported('OK.')).passages.length, 1)
        await click('Restore example')
        await page.locator('#edit-source:focus').waitFor()
        await page.getByText('By the backwater', { exact: true }).waitFor()
        await inspect(1440)
        assert.deepEqual(errors, [])
        assert.deepEqual(requests, [])
        console.log('verified ' + name + ' | ' + samples + ' passages, ' + layouts + ' JSON files, ' +
            snapshots + ' axe snapshots, no external traffic')
    } finally { await context.close() }
}

serve(async url => {
    const names = process.argv.slice(2)
    for (const name of names.length ? names : ['chromium']) {
        const engine = { chromium, firefox, webkit }[name]
        assert.ok(engine, 'Użyj chromium, firefox lub webkit.')
        const browser = await engine.launch({ headless: true })
        try { await run(browser, url, name) }
        finally { await browser.close() }
    }
}).catch(error => {
    console.error(error)
    process.exitCode = 1
})
