'use strict'
const { createServer } = require('node:http')
const { once } = require('node:events')
const fs = require('node:fs/promises')
const path = require('node:path')
const types = {
    '.js': 'text/javascript', '.mjs': 'text/javascript', '.html': 'text/html; charset=utf-8',
    '.json': 'application/json', '.wasm': 'application/wasm', '.css': 'text/css',
    '.svg': 'image/svg+xml', '.woff2': 'font/woff2'
}

async function serve(run) {
    const site = path.resolve(process.env.FRAGMENT_LAB_SITE || path.join(__dirname, '../../artifacts/lab/wwwroot'))
    await fs.access(path.join(site, 'index.html'))
    const server = createServer(async (req, res) => {
        try {
            const url = new URL(req.url, 'http://127.0.0.1')
            const file = path.resolve(site, url.pathname === '/' ? 'index.html' : '.' + decodeURIComponent(url.pathname))
            if (!file.startsWith(site + path.sep)) throw new Error()
            const data = await fs.readFile(file)
            res.setHeader('content-type', types[path.extname(file)] || 'application/octet-stream')
            res.end(data)
        } catch { res.writeHead(404).end() }
    })
    server.listen(0, '127.0.0.1')
    try {
        await once(server, 'listening')
        await run('http://127.0.0.1:' + server.address().port)
    } finally {
        await new Promise(resolve => {
            server.close(resolve)
            server.closeAllConnections()
        })
    }
}

module.exports = { serve }
