// SkillTree home: 3D tilt on cards + the self-typing code editor in the hero.
(function () {
    var motionOK = window.matchMedia('(prefers-reduced-motion: no-preference)').matches;

    /* ---------- typing code ---------- */
    var CODE = [
        [['public ', 'k'], ['class ', 'k'], ['Student', 't'], [' : ', ''], ['Person', 't']],
        [['{', '']],
        [['    public ', 'k'], ['int ', 'k'], ['Xp { ', ''], ['get', 'k'], ['; ', ''], ['private set', 'k'], ['; }', '']],
        [],
        [['    // every topic grows the tree', 'c']],
        [['    public ', 'k'], ['void ', 'k'], ['Learn', 'm'], ['(', ''], ['Topic ', 't'], ['topic)', '']],
        [['    {', '']],
        [['        Xp += topic.', ''], ['Complete', 'm'], ['();', '']],
        [['        Console.', ''], ['WriteLine', 'm'], ['(', ''], ['$"{Name} grew a leaf"', 's'], [');', '']],
        [['    }', '']],
        [['}', '']]
    ];
    var TOTAL = 0;
    CODE.forEach(function (line) { line.forEach(function (t) { TOTAL += t[0].length; }); TOTAL += 1; });

    function esc(t) { return t.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;'); }

    function render(count) {
        var left = count, html = '';
        for (var i = 0; i < CODE.length; i++) {
            if (left < 0) break;
            var row = '';
            for (var j = 0; j < CODE[i].length && left > 0; j++) {
                var text = CODE[i][j][0].slice(0, left);
                left -= text.length;
                row += CODE[i][j][1] ? '<span class="' + CODE[i][j][1] + '">' + esc(text) + '</span>' : esc(text);
            }
            var lineDone = left > 0;
            left -= 1;
            if (!lineDone || i === CODE.length - 1 || left < 0) row += '<span class="caret"></span>';
            html += '<span class="ln">' + row + '</span>';
            if (!lineDone) break;
        }
        return html;
    }

    var typed = 0, pause = 0;
    function tick() {
        var box = document.querySelector('.hh-typer');
        if (box) {
            if (!motionOK) { box.innerHTML = render(TOTAL); }
            else if (pause > 0) { pause--; }
            else {
                typed++;
                if (typed > TOTAL) { typed = 0; }
                box.innerHTML = render(typed);
                if (typed === TOTAL) pause = 90;
            }
        }
        setTimeout(tick, motionOK ? 45 : 1000);
    }
    tick();

    /* ---------- 3D tilt ---------- */
    if (!window.matchMedia('(hover: hover)').matches || !motionOK) return;

    var SELECTOR = '.hh-card, .hm-box, .hm-ticket, .hm-bd, .hm-path, .hm-end';
    var current = null;

    function strength(el) {
        if (el.classList.contains('hm-path') || el.classList.contains('hm-end')) return 2;
        if (el.classList.contains('hm-bd')) return 9;
        return 4;
    }

    function reset(el) {
        el.style.transition = 'transform .6s cubic-bezier(.2,.7,.3,1), box-shadow .6s';
        el.style.transform = '';
        el.classList.remove('tilting');
        var bg = el.querySelector('.hh-bg'), scene = el.querySelector('.hh-scene');
        if (bg) bg.style.transform = '';
        if (scene) scene.style.transform = '';
    }

    document.addEventListener('mousemove', function (e) {
        var el = e.target.closest ? e.target.closest(SELECTOR) : null;
        if (current && current !== el) { reset(current); current = null; }
        if (!el) return;

        current = el;
        var r = el.getBoundingClientRect();
        var px = (e.clientX - r.left) / r.width - 0.5;
        var py = (e.clientY - r.top) / r.height - 0.5;
        var s = strength(el);
        var lift = el.classList.contains('hm-bd') ? -6 : -3;

        el.style.transition = 'transform .15s ease-out, box-shadow .4s';
        el.style.transform = 'perspective(1200px) rotateX(' + (-py * s) + 'deg) rotateY(' + (px * s) + 'deg) translateY(' + lift + 'px)';
        el.classList.add('tilting');
        el.style.setProperty('--gx', ((px + 0.5) * 100) + '%');
        el.style.setProperty('--gy', ((py + 0.5) * 100) + '%');

        var bg = el.querySelector('.hh-bg'), scene = el.querySelector('.hh-scene');
        if (bg) bg.style.transform = 'translate(' + (-px * 12) + 'px,' + (-py * 8) + 'px)';
        if (scene) scene.style.transform = 'translate(' + (px * 16) + 'px,' + (py * 10) + 'px)';
    }, { passive: true });

    document.addEventListener('mouseleave', function () { if (current) { reset(current); current = null; } });
})();
