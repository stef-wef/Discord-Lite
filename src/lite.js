// Discord Lite – läuft in der Discord-Seite. __CSS__ und __MODE__ setzt MainForm.cs ein.
(function () {
  'use strict';
  if (window.top !== window || window.__dlite || location.protocol === 'about:') return;

  var CSS = __CSS__;
  var mode = __MODE__;
  var CLUTTER = /^(server-hub|events?|server[- ]boosts?|kanäle & rollen|channels & roles|server-guide|server guide|server-shop|server shop|durchsuchen|browse channels|abonnements|server subscriptions)$/;

  function post(msg) {
    try { window.chrome.webview.postMessage(msg); } catch (e) { }
  }

  function hasClass(el, part) {
    return typeof el.className === 'string' && el.className.indexOf(part) !== -1;
  }

  function role(el, name) {
    if (el && el.getAttribute('data-dlite-role') !== name) el.setAttribute('data-dlite-role', name);
  }

  function ensureBase() {
    var root = document.documentElement;
    if (!root) return;
    if (root.getAttribute('data-dlite-mode') !== mode) root.setAttribute('data-dlite-mode', mode);
    if (!document.getElementById('dlite-style')) {
      var s = document.createElement('style');
      s.id = 'dlite-style';
      s.textContent = CSS;
      (document.head || root).appendChild(s);
    }
  }

  // Discords Klassennamen haben wechselnde Endungen, deshalb werden die Bereiche einmal erkannt und markiert.
  function sync() {
    ensureBase();
    var call = document.querySelector("[class*='callContainer_']");
    var page = document.querySelector("[class*='page_']");
    if (!page) {
      var anchor = call || document.querySelector("[class*='chat_']");
      page = anchor && anchor.parentElement && anchor.parentElement.parentElement;
    }
    if (!page || !page.parentElement) return;
    role(page, 'page');

    var content = page.parentElement;
    var base = content.parentElement;
    for (var w = content, n = 0; w && n < 6; w = w.parentElement, n++) {
      if (hasClass(w, 'base_') && getComputedStyle(w).display === 'grid') { base = w; break; }
    }
    if (base) {
      role(base, 'base-grid');
      Array.prototype.forEach.call(base.children, function (k) {
        if (k.contains(page)) return;
        if (hasClass(k, 'bar_')) role(k, 'title-bar');
        else if (hasClass(k, 'notice_')) role(k, 'notice');
      });
    }

    Array.prototype.forEach.call(content.children, function (k) {
      if (k === page || k.contains(page) || (call && k.contains(call))) return;
      var rail = k.querySelector("nav[class*='guilds_']");
      if (!rail && !hasClass(k, 'sidebar_')) return;
      role(k, 'sidebar');
      role(rail, 'guilds-rail');
      role(k.querySelector("[class*='sidebarList_']"), 'channels-sidebar');
    });

    var aside = page.querySelectorAll('aside[aria-label]');
    for (var a = 0; a < aside.length; a++) {
      if (call && aside[a].contains(call)) continue;
      if (/mitglied|member/i.test(aside[a].getAttribute('aria-label'))) role(aside[a], 'member-list');
    }

    var channels = document.getElementById('channels');
    if (channels) {
      var items = channels.querySelectorAll('li');
      var last = null;
      for (var i = 0; i < items.length && i < 15; i++) {
        var li = items[i];
        var text = (li.textContent || '').trim().toLowerCase().replace(/\s+/g, ' ').replace(/\s*(neu|new)$/, '');
        // Listenelemente werden von Discord wiederverwendet: alte Markierung zurücknehmen
        if (!li.querySelector("a[data-list-item-id^='channels___']") && CLUTTER.test(text)) {
          role(li, 'server-clutter');
          last = li;
        } else if (li.getAttribute('data-dlite-role') === 'server-clutter') {
          li.removeAttribute('data-dlite-role');
        }
      }
      var next = last && last.nextElementSibling;
      if (next && (hasClass(next, 'sectionDivider_') || next.querySelector("[class*='sectionDivider_']"))) role(next, 'server-clutter');
    }

    if (mode === 'call' && !page.hasAttribute('data-dlite-fill')) {
      var r = page.getBoundingClientRect();
      if (window.innerWidth > 0 && (r.width < window.innerWidth * 0.5 || r.height < window.innerHeight * 0.5)) {
        page.setAttribute('data-dlite-fill', '');
      }
    } else if (mode !== 'call') {
      page.removeAttribute('data-dlite-fill');
    }
  }

  var pending = 0;
  function schedule() {
    if (pending) return;
    pending = setTimeout(function () {
      pending = 0;
      try { sync(); } catch (e) { }
    }, 250);
  }

  // ---------- Sprachstatus für den Call-Tab, Mikro und Ton für die Tastenkürzel ----------
  function audioButtons() {
    return document.querySelectorAll("[class*='panels_'] button[class*='audioButtonWithMenu_']");
  }

  function hangupButton() {
    return document.querySelector("[class*='panels_'] button[aria-label='Verbindung trennen'], [class*='panels_'] button[aria-label='Disconnect']");
  }

  // Kanalname unter "Sprachchat verbunden": gibt es nur im Call, in jeder Sprache
  function callLink() {
    return document.querySelector("[class*='panels_'] a[href*='/channels/']");
  }

  // ---------- Erkanntes Spiel: die App meldet es, Discord zeigt es nach seinen eigenen Aktivitätseinstellungen ----------
  var game = null, sentGame = '0';
  function sendGame() {
    var key = (audioButtons().length ? '1' : '0') + (game ? game.id + game.start : '');
    if (key === sentGame) return;
    try {
      window.Vencord.Webpack.Common.FluxDispatcher.dispatch({
        type: 'LOCAL_ACTIVITY_UPDATE',
        socketId: 'DiscordLite',
        pid: game ? game.pid : 0,
        activity: game ? { application_id: game.id, name: game.name, type: 0, flags: 0, timestamps: { start: game.start } } : null
      });
      sentGame = key;
    } catch (e) { } // Discord oder Vencord noch nicht bereit: nächster Versuch in einer Sekunde
  }

  var lastState = '';
  function report() {
    sendGame();
    var state = 'voice:' + (audioButtons().length ? 1 : 0) + (hangupButton() || callLink() ? 1 : 0);
    if (state !== lastState) { lastState = state; post(state); }
  }

  window.__dlite = {
    setMode: function (m) {
      mode = m;
      ensureBase();
      try { sync(); } catch (e) { }
    },
    showCall: function () {
      var link = callLink();
      if (link && link.getAttribute('href') !== location.pathname) link.click();
    },
    game: function (g) { game = g; sendGame(); },
    cmd: function (name) {
      var target = audioButtons()[name === 'mute' ? 0 : 1];
      if (target) target.click();
    }
  };

  document.addEventListener('keydown', function (e) {
    if (e.altKey && !e.ctrlKey && !e.shiftKey && !e.metaKey && /^Digit[123]$/.test(e.code)) {
      e.preventDefault();
      e.stopImmediatePropagation();
      post('mode:' + ['call', 'server', 'all'][+e.code.charAt(5) - 1]);
    }
  }, true);

  function boot() {
    schedule();
    new MutationObserver(function (list) {
      for (var i = 0; i < list.length; i++) {
        if (list[i].addedNodes.length) { schedule(); return; }
      }
    }).observe(document.documentElement, { childList: true, subtree: true });
    setInterval(report, 1000);
    ensureBase();
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
  else boot();
})();
