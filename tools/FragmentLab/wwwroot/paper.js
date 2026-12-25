// Applying an edit restores focus to a button. Cancel this key's native
// activation so Firefox cannot immediately open the editor again.
document.addEventListener('keydown', event => {
    if (event.target.id === 'draft' && event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
        if (event.isComposing) event.stopPropagation();
        else event.preventDefault();
    }
}, { capture: true });

window.paper = {
    language(lang) {
        document.documentElement.lang = lang;
        const url = new URL(location.href);
        url.searchParams.set('lang', lang);
        history.replaceState(history.state, '', url);
    },
    focus(id) {
        document.getElementById(id)?.focus({preventScroll: true});
    },
    reveal() {
        const panel = document.getElementById('source');
        const anchor = document.getElementById('selected-text');
        if (!panel || !anchor) return;
        const top = anchor.getBoundingClientRect().top - panel.getBoundingClientRect().top;
        const height = anchor.getBoundingClientRect().height;
        if (top < 10 || top + height > panel.clientHeight - 10)
            panel.scrollTop += top - Math.max(12, (panel.clientHeight - height) / 2);
    },
    async copy(value) {
        await navigator.clipboard.writeText(value);
    },
    download(bytes) {
        const url = URL.createObjectURL(new Blob([bytes], {type: 'application/json'}));
        const link = document.createElement('a');
        link.href = url;
        link.download = 'passages.json';
        document.body.append(link);
        try { link.click(); }
        finally {
            link.remove();
            setTimeout(() => URL.revokeObjectURL(url), 1200);
        }
    }
};

// Recompute the visible area when a phone rotates or the layout switches columns.
let scheduled;
window.addEventListener('resize', () => {
    cancelAnimationFrame(scheduled);
    scheduled = requestAnimationFrame(() => window.paper.reveal());
});
