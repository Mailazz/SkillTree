window.stShell = {
    scrollHandler: null,

    init: function () {
        var bar = document.getElementById('spi');
        var top = document.querySelector('.tb');
        if (!bar || !top) return;
        if (stShell.scrollHandler) window.removeEventListener('scroll', stShell.scrollHandler);
        stShell.scrollHandler = function () {
            var h = document.documentElement;
            var max = h.scrollHeight - h.clientHeight;
            bar.style.width = (max > 0 ? h.scrollTop / max * 100 : 0) + '%';
            top.classList.toggle('sc', h.scrollTop > 8);
        };
        window.addEventListener('scroll', stShell.scrollHandler, { passive: true });
        stShell.scrollHandler();
    },

    greeting: function () {
        var hour = new Date().getHours();
        if (hour < 12) return 'Good morning';
        if (hour < 17) return 'Good afternoon';
        return 'Good evening';
    },

    reveal: function () {
        // fallback: whatever is on screen or above it is always shown, even if it was rendered later
        if (!stShell.revealScroll) {
            stShell.revealScroll = function () {
                var limit = window.innerHeight * 0.95;
                document.querySelectorAll('.rv:not(.in)').forEach(function (e) {
                    if (e.getBoundingClientRect().top < limit) e.classList.add('in');
                });
            };
            window.addEventListener('scroll', stShell.revealScroll, { passive: true });
            setInterval(stShell.revealScroll, 800);
        }
        var items = document.querySelectorAll('.rv:not(.in)');
        var vh = window.innerHeight;
        items.forEach(function (e) {
            var r = e.getBoundingClientRect();
            if (r.top < vh * 0.9) e.classList.add('in');
        });
        document.documentElement.classList.add('js');
        if (!('IntersectionObserver' in window)) {
            items.forEach(function (e) { e.classList.add('in'); });
            return;
        }
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (x) {
                if (x.isIntersecting) { x.target.classList.add('in'); io.unobserve(x.target); }
            });
        }, { threshold: 0.15 });
        document.querySelectorAll('.rv:not(.in)').forEach(function (e) { io.observe(e); });
    },

    clearReveal: function () {
        document.documentElement.classList.remove('js');
    }
};
