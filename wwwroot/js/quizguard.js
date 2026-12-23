// SkillTree quiz guard.
// 1. Every SkillTree tab answers "who is open?" on a BroadcastChannel, so the quiz can see other SkillTree tabs.
// 2. Before the quiz: counts other SkillTree tabs and looks for things that browser extensions inject into the page.
// 3. During the quiz (fullscreen): leaving the tab or window, opening another SkillTree tab, opening an extension
//    popup or side panel (focus loss or resize), leaving fullscreen or an extension changing the page cancels the quiz.
// A web page cannot list the user's other websites or installed extensions, so this catches what a page can see.
window.stQuiz = (function () {
    var myId = Math.random().toString(36).slice(2);
    var channel = ('BroadcastChannel' in window) ? new BroadcastChannel('skilltree-presence') : null;
    var pongs = {};
    var armed = false, tripped = false, ref = null, baseW = 0, baseH = 0, observer = null, timerId = null, checkId = null, needFull = false;

    if (channel) {
        channel.onmessage = function (e) {
            var m = e.data || {};
            if (m.from === myId) return;
            if (m.type === 'ping') channel.postMessage({ type: 'pong', from: myId, to: m.from });
            if (m.type === 'pong' && m.to === myId) pongs[m.from] = Date.now();
            if (armed && (m.type === 'hello' || m.type === 'ping')) trip('Another SkillTree tab was opened');
        };
        channel.postMessage({ type: 'hello', from: myId });
    }

    var extAttr = /^(data-gr-|data-new-gr|data-lt-|data-gramm|grammarly|data-darkreader|data-extension|data-quillbot|data-monica|data-wxt|data-maxai|data-sider)/i;

    function injected() {
        var found = {};
        var all = document.querySelectorAll('*');
        for (var i = 0; i < all.length && i < 6000; i++) {
            var el = all[i];
            var tag = el.tagName.toLowerCase();
            if (tag.indexOf('-') > 0) found['<' + tag + '>'] = 1;
            if (tag === 'iframe' && !el.hasAttribute('data-st')) found['an iframe from ' + (el.src ? el.src.split('/')[2] || 'a page' : 'an extension')] = 1;
            if (el.shadowRoot && tag.indexOf('-') < 0 && el !== document.body) found['a hidden panel'] = 1;
        }
        [document.documentElement, document.body].forEach(function (el) {
            for (var j = 0; j < el.attributes.length; j++) {
                if (extAttr.test(el.attributes[j].name)) found[el.attributes[j].name.replace(/^data-/, '')] = 1;
            }
        });
        Array.prototype.forEach.call(document.documentElement.children, function (c) {
            var t = c.tagName.toLowerCase();
            if (t !== 'head' && t !== 'body') found['<' + t + '>'] = 1;
        });
        return Object.keys(found).slice(0, 6);
    }

    function countOthers(done) {
        if (!channel) { done(0); return; }
        pongs = {};
        channel.postMessage({ type: 'ping', from: myId });
        setTimeout(function () { done(Object.keys(pongs).length); }, 450);
    }

    // ---------- before the quiz: report status every second ----------
    function watch(dotnet) {
        stopWatch();
        var run = function () {
            countOthers(function (n) {
                if (!checkId) return;
                dotnet.invokeMethodAsync('Precheck', n, injected(), !!document.documentElement.requestFullscreen).catch(function () { });
            });
        };
        checkId = setInterval(run, 1200);
        run();
    }
    function stopWatch() { if (checkId) { clearInterval(checkId); checkId = null; } }

    function enterFullscreen() {
        var el = document.documentElement;
        if (el.requestFullscreen && !document.fullscreenElement) {
            el.requestFullscreen({ navigationUI: 'hide' }).catch(function () { });
        }
    }

    function exitFullscreen() {
        if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(function () { });
    }

    // ---------- during the quiz ----------
    function trip(reason) {
        if (!armed || tripped) return;
        tripped = true;
        disarm(true);
        if (ref) ref.invokeMethodAsync('Tripped', reason).catch(function () { });
    }

    function onVisibility() { if (document.visibilityState === 'hidden') trip('You switched to another tab or window'); }
    function onBlur() { setTimeout(function () { if (armed && !document.hasFocus()) trip('You left the quiz window (another app, window, popup or extension)'); }, 250); }
    function onFull() { if (needFull && !document.fullscreenElement) trip('You left fullscreen'); }
    function onResize() {
        if (Math.abs(window.innerWidth - baseW) > 90 || Math.abs(window.innerHeight - baseH) > 90) trip('The window changed size (a side panel, extension or another window was opened)');
    }
    function block(e) { e.preventDefault(); }
    function onKey(e) {
        var k = (e.key || '').toLowerCase();
        if ((e.ctrlKey || e.metaKey) && ['c', 'v', 'x', 'p', 's', 'u', 'a'].indexOf(k) >= 0) e.preventDefault();
        if (k === 'f12' || ((e.ctrlKey || e.metaKey) && e.shiftKey && ['i', 'j', 'c'].indexOf(k) >= 0)) { e.preventDefault(); trip('Developer tools were opened'); }
    }

    function arm(dotnet, endsAtMs) {
        stopWatch();
        ref = dotnet; tripped = false; armed = false;
        needFull = !!document.fullscreenElement;
        setTimeout(function () {
            if (tripped) return;
            baseW = window.innerWidth; baseH = window.innerHeight;
            needFull = !!document.fullscreenElement;
            armed = true;
            document.addEventListener('visibilitychange', onVisibility);
            window.addEventListener('blur', onBlur);
            document.addEventListener('fullscreenchange', onFull);
            window.addEventListener('resize', onResize);
            ['copy', 'cut', 'paste', 'contextmenu', 'selectstart', 'dragstart'].forEach(function (n) { document.addEventListener(n, block); });
            document.addEventListener('keydown', onKey);
            observer = new MutationObserver(function (list) {
                for (var i = 0; i < list.length; i++) {
                    var m = list[i];
                    if (m.type === 'attributes' && extAttr.test(m.attributeName || '')) { trip('A browser extension changed the quiz page'); return; }
                    for (var j = 0; j < m.addedNodes.length; j++) {
                        var n = m.addedNodes[j];
                        if (n.nodeType !== 1) continue;
                        var tag = n.tagName.toLowerCase();
                        if (tag.indexOf('-') > 0 || (tag === 'iframe' && !n.hasAttribute('data-st'))) { trip('A browser extension added something to the quiz page'); return; }
                    }
                }
            });
            observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: undefined });
            if (!document.hasFocus()) trip('You left the quiz window');
        }, 1200);

        // countdown shown in #quizTimer; when it reaches 0 the quiz is submitted
        if (timerId) clearInterval(timerId);
        timerId = setInterval(function () {
            var left = Math.max(0, Math.round((endsAtMs - Date.now()) / 1000));
            var el = document.getElementById('quizTimer');
            if (el) {
                el.textContent = Math.floor(left / 60) + ':' + ('0' + (left % 60)).slice(-2);
                el.classList.toggle('low', left <= 60);
            }
            if (left <= 0) {
                clearInterval(timerId); timerId = null;
                if (armed && !tripped) { disarm(true); dotnet.invokeMethodAsync('TimeUp').catch(function () { }); }
            }
        }, 500);
    }

    function disarm(keepTimer) {
        armed = false;
        document.removeEventListener('visibilitychange', onVisibility);
        window.removeEventListener('blur', onBlur);
        document.removeEventListener('fullscreenchange', onFull);
        window.removeEventListener('resize', onResize);
        ['copy', 'cut', 'paste', 'contextmenu', 'selectstart', 'dragstart'].forEach(function (n) { document.removeEventListener(n, block); });
        document.removeEventListener('keydown', onKey);
        if (observer) { observer.disconnect(); observer = null; }
        if (!keepTimer && timerId) { clearInterval(timerId); timerId = null; }
        if (keepTimer && timerId) { clearInterval(timerId); timerId = null; }
    }

    function finish() {
        stopWatch();
        disarm(false);
        exitFullscreen();
        ref = null;
    }

    return { watch: watch, stopWatch: stopWatch, enterFullscreen: enterFullscreen, arm: arm, finish: finish, injected: injected };
})();
