// Discord Lite – Ton beim Streamen. Läuft vor Vencord, damit auch dessen Auswahlfenster hier durchgeht.
// Discord verlangt zwar Ton, sagt dem Browser aber nicht, welchen: ohne diese Angaben bleibt der Stream stumm.
(function () {
  'use strict';
  var md = navigator.mediaDevices;
  if (window.top !== window || !md || !md.getDisplayMedia || window.__dliteShare) return;
  window.__dliteShare = true;

  var original = md.getDisplayMedia;
  function post(msg) {
    try { window.chrome.webview.postMessage(msg); } catch (e) { }
  }

  md.getDisplayMedia = function (options) {
    if (!options || !options.audio || options.systemAudio === 'exclude') return original.call(md, options);
    var o = Object.assign({}, options);
    // Ohne Discords eigenen Ton, sonst hören sich die Zuschauer selbst
    o.audio = Object.assign({}, typeof o.audio === 'object' ? o.audio : {}, { restrictOwnAudio: true });
    o.systemAudio = 'include';
    if (!o.windowAudio) o.windowAudio = 'window'; // bei einem Fenster nur der Ton dieses Programms
    var result = original.call(md, o);
    post('share:1'); // die App schaltet im Auswahlfenster den Ton ein
    var done = function () { post('share:0'); };
    result.then(done, done);
    return result;
  };
})();
