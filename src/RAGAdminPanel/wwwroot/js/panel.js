window.ragPanel = {
    async download(name, reference) {
        const url = URL.createObjectURL(new Blob([await reference.arrayBuffer()], {type: 'application/json'}));
        const link = document.createElement('a');
        link.href = url;
        link.download = name;
        document.body.append(link);
        try { link.click(); }
        finally {
            link.remove();
            setTimeout(() => URL.revokeObjectURL(url), 1200);
        }
    },
    copy(value) { return navigator.clipboard.writeText(value); }
};
