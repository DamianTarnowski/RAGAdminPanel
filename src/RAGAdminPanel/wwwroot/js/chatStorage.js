window.chatStorage = {
  load: function(key) {
    try {
      const v = localStorage.getItem(key);
      return v ? JSON.parse(v) : null;
    } catch { return null; }
  },
  save: function(key, obj) {
    try { localStorage.setItem(key, JSON.stringify(obj)); } catch {}
  },
  remove: function(key) {
    try { localStorage.removeItem(key); } catch {}
  }
};



