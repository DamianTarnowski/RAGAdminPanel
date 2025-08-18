window.chatScroll = {
  _lastCall: 0,
  _pending: false,
  _throttleMs: 50,
  scrollToBottom: function (elementId) {
    var now = Date.now();
    var elapsed = now - this._lastCall;
    if (elapsed < this._throttleMs) {
      if (this._pending) return;
      this._pending = true;
      var delay = this._throttleMs - elapsed;
      var self = this;
      setTimeout(function () {
        self._pending = false;
        self._doScroll(elementId);
        self._lastCall = Date.now();
      }, delay);
      return;
    }
    this._doScroll(elementId);
    this._lastCall = now;
  },
  _doScroll: function (elementId) {
    try {
      var el = document.getElementById(elementId);
      if (!el) return;
      el.scrollTop = el.scrollHeight;
    } catch (e) {
      // no-op
    }
  }
};


