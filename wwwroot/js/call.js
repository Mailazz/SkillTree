window.stCall = (function () {
    var conn = null;
    var local = null;
    var screenStream = null;
    var cfg = null;
    var peers = {};
    var roster = {};
    var tiles = {};
    var mic = false;
    var cam = false;
    var sharing = false;
    var started = false;
    var unread = 0;
    var chatOpen = false;
    var perm = { mic: false, cam: false };     // what the teacher allows this student to turn on
    var hand = false;
    var toastTimer = null;
    var mediaBusy = false;
    var mediaMsg = false;

    var ICON_MIC = '<svg viewBox="0 0 24 24"><rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v3"/></svg>';
    var ICON_CAM = '<svg viewBox="0 0 24 24"><rect x="3" y="6" width="13" height="12" rx="3"/><path d="M16 10.5l5-3v9l-5-3"/></svg>';

    function toast(text) {
        var el = $('callToast');
        if (!el) return;
        el.textContent = text;
        el.classList.add('show');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { el.classList.remove('show'); }, 3500);
    }

    function $(id) { return document.getElementById(id); }

    function setStatus(text) {
        var el = $('callStatus');
        if (el) el.textContent = text || '';
    }

    function updateCount() {
        var n = Object.keys(roster).length + 1;
        var el = $('callCount');
        if (el) el.textContent = n + (n === 1 ? ' person' : ' people') + ' in the room';
    }

    function initial(name) {
        return (name || '?').trim().charAt(0).toUpperCase();
    }

    function makeTile(id, name, role, self) {
        if (tiles[id]) return tiles[id];
        var el = document.createElement('div');
        el.className = 'tile' + (self ? ' self' : '') + (role === 'Teacher' ? ' teacher' : '');
        el.innerHTML =
            '<video autoplay playsinline' + (self ? ' muted' : '') + '></video>' +
            '<div class="tile-off"><span class="tile-av"></span></div>' +
            '<div class="tile-msg"></div>' +
            '<div class="tile-name"><span class="tile-mic"></span><b></b></div>' +
            '<div class="tile-hand">✋ Hand raised</div>' +
            (cfg.isTeacher && !self && role === 'Student'
                ? '<div class="tile-ctl"><button type="button" data-a="mic">' + ICON_MIC + '<span>Allow mic</span></button>' +
                  '<button type="button" data-a="cam">' + ICON_CAM + '<span>Allow video</span></button></div>'
                : '');
        el.querySelector('.tile-av').textContent = initial(name);
        if (cfg.isTeacher && !self && role === 'Student') {
            el.querySelector('.tile-ctl').addEventListener('click', function (e) {
                var b = e.target.closest('button');
                if (!b || !conn) return;
                var r = roster[id] || {};
                var micA = !!r.micAllowed, camA = !!r.camAllowed;
                if (b.dataset.a === 'mic') micA = !micA; else camA = !camA;
                conn.invoke('SetPermission', id, micA, camA).catch(function () { });
            });
        }
        el.querySelector('.tile-name b').textContent = (self ? 'You' : name) + (role === 'Teacher' && !self ? ' (Teacher)' : '');
        $('callGrid').appendChild(el);
        var r0 = roster[id] || {};
        var t = { el: el, video: el.querySelector('video'), msg: el.querySelector('.tile-msg'), mic: !!r0.mic, cam: !!r0.cam, hasStream: false };
        tiles[id] = t;
        refreshTile(t);
        layoutGrid();
        return t;
    }

    function setTileState(id, micOn, camOn) {
        var t = tiles[id];
        if (!t) return;
        t.mic = micOn;
        t.cam = camOn;
        refreshTile(t);
    }

    function refreshTile(t) {
        t.el.classList.toggle('cam-off', !t.cam || !t.hasStream);
        t.el.classList.toggle('mic-off', !t.mic);
    }

    // teacher view: show the student's permissions and raised hand on the tile
    function refreshPerm(id) {
        var t = tiles[id], r = roster[id];
        if (!t || !r) return;
        t.el.classList.toggle('hand', !!r.hand);
        var ctl = t.el.querySelector('.tile-ctl');
        if (!ctl) return;
        var bm = ctl.querySelector('[data-a="mic"]'), bc = ctl.querySelector('[data-a="cam"]');
        bm.classList.toggle('allowed', !!r.micAllowed);
        bm.querySelector('span').textContent = r.micAllowed ? 'Mute & block mic' : 'Allow mic';
        bc.classList.toggle('allowed', !!r.camAllowed);
        bc.querySelector('span').textContent = r.camAllowed ? 'Stop video' : 'Allow video';
    }

    function layoutGrid() {
        var grid = $('callGrid');
        if (!grid) return;
        var others = grid.querySelectorAll('.tile:not(.self)').length;
        grid.setAttribute('data-count', Math.min(others, 12));
    }

    function removeTile(id) {
        var t = tiles[id];
        if (!t) return;
        t.video.srcObject = null;
        if (t.el.parentNode) t.el.parentNode.removeChild(t.el);
        delete tiles[id];
        layoutGrid();
    }

    function mediaStatus(text) {
        mediaMsg = !!text;
        setStatus(text);
    }

    function trackOf(kind) {
        var list = kind === 'audio' ? local.getAudioTracks() : local.getVideoTracks();
        return list.length ? list[0] : null;
    }

    function kindOf(t) {
        return t.receiver && t.receiver.track ? t.receiver.track.kind : null;
    }

    // puts our current mic / camera (or nothing yet) on every audio and video line of a connection
    async function attachLocal(pc) {
        var jobs = [];
        pc.getTransceivers().forEach(function (t) {
            var kind = kindOf(t);
            if ((kind !== 'audio' && kind !== 'video') || t.stopped) return;
            try { t.direction = 'sendrecv'; } catch (e) { }
            try { if (t.sender.setStreams) t.sender.setStreams(local); } catch (e) { }
            var track = kind === 'video' && sharing && screenStream ? screenStream.getVideoTracks()[0] : trackOf(kind);
            jobs.push(t.sender.replaceTrack(track || null).catch(function () { }));
        });
        await Promise.all(jobs);
    }

    function pushTrack(track) {
        local.addTrack(track);
        Object.keys(peers).forEach(function (id) {
            peers[id].pc.getTransceivers().forEach(function (t) {
                if (kindOf(t) !== track.kind || t.stopped) return;
                if (track.kind === 'video' && sharing) return;
                t.sender.replaceTrack(track).catch(function () { });
            });
        });
        var me = tiles.self;
        if (me && track.kind === 'video' && !sharing) {
            me.video.srcObject = local;
            me.hasStream = true;
            var p = me.video.play();
            if (p && p.catch) p.catch(function () { });
        }
        track.onended = function () {
            try { local.removeTrack(track); } catch (e) { }
            if (track.kind === 'audio' && mic) setMic(false);
            if (track.kind === 'video' && cam) setCam(false);
        };
    }

    // asks the browser for the mic or camera only when the person turns it on
    async function acquire(kind) {
        var have = trackOf(kind);
        if (have && have.readyState === 'live') return have;
        if (have) local.removeTrack(have);
        var what = kind === 'audio' ? 'microphone' : 'camera';
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            mediaStatus('Your ' + what + ' needs https or localhost.');
            return null;
        }
        var c = kind === 'audio'
            ? { audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } }
            : { video: cfg.isTeacher
                ? { width: { ideal: 960 }, height: { ideal: 540 }, frameRate: { ideal: 24, max: 30 } }
                : { width: { ideal: 480 }, height: { ideal: 360 }, frameRate: { ideal: 15, max: 20 } } };
        try {
            var stream = await navigator.mediaDevices.getUserMedia(c);
            var track = kind === 'audio' ? stream.getAudioTracks()[0] : stream.getVideoTracks()[0];
            if (!track) throw { name: 'NotFoundError' };
            pushTrack(track);
            if (mediaMsg) mediaStatus('');
            return track;
        } catch (e) {
            var n = e && e.name;
            if (n === 'NotAllowedError' || n === 'SecurityError')
                mediaStatus('The browser blocked your ' + what + '. Click the icon at the left of the address bar, allow the ' + what + ', then press the button again.');
            else if (n === 'NotFoundError' || n === 'OverconstrainedError')
                mediaStatus('No ' + what + ' found on this device.');
            else if (n === 'NotReadableError' || n === 'AbortError')
                mediaStatus('Your ' + what + ' is busy in another app. Close it there and press the button again.');
            else
                mediaStatus('Could not start your ' + what + '. Press the button again.');
            return null;
        }
    }

    function updateButtons() {
        var b;
        b = $('btnMic'); if (b) { b.classList.toggle('off', !mic); b.classList.toggle('locked', !perm.mic); b.querySelector('span').textContent = mic ? 'Mute' : (perm.mic ? 'Unmute' : 'Mic locked'); }
        b = $('btnCam'); if (b) { b.classList.toggle('off', !cam); b.classList.toggle('locked', !perm.cam); b.querySelector('span').textContent = cam ? 'Stop video' : (perm.cam ? 'Start video' : 'Video locked'); }
        b = $('btnHand'); if (b) { b.classList.toggle('hand-up', hand); b.querySelector('span').textContent = hand ? 'Lower hand' : 'Raise hand'; }
        b = $('btnShare'); if (b) { b.classList.toggle('on', sharing); b.querySelector('span').textContent = sharing ? 'Stop sharing' : 'Share screen'; }
    }

    function sendState() {
        if (conn && conn.state === 'Connected') conn.invoke('SetState', mic, cam).catch(function () { });
    }

    function setMic(on) {
        mic = on;
        if (local) local.getAudioTracks().forEach(function (t) { t.enabled = on; });
        setTileState('self', mic, cam);
        updateButtons();
        sendState();
    }

    function setCam(on) {
        cam = on;
        if (local) local.getVideoTracks().forEach(function (t) { t.enabled = on; });
        setTileState('self', mic, cam || sharing);
        updateButtons();
        sendState();
    }

    function toggleHand() {
        if (cfg.isTeacher || !conn) return;
        hand = !hand;
        updateButtons();
        conn.invoke('RaiseHand', hand).catch(function () { });
        if (hand) toast('Your hand is raised. The teacher will let you speak.');
    }

    function onPermission(m, c) {
        var hadMic = perm.mic, hadCam = perm.cam;
        perm.mic = m;
        perm.cam = c;
        if (m) hand = false;
        if (!m && mic) setMic(false);
        if (!c && cam) setCam(false);
        updateButtons();
        if (m && !hadMic) toast('The teacher lets you speak now. Press Unmute.');
        else if (!m && hadMic) toast('The teacher muted your microphone.');
        else if (c && !hadCam) toast('The teacher lets you turn on your camera.');
        else if (!c && hadCam) toast('The teacher turned off your camera.');
    }

    async function toggleMic() {
        if (!cfg.isTeacher && !perm.mic && !mic) { toast('Your mic is locked. Press Raise hand and wait for the teacher.'); return; }
        if (mediaBusy) return;
        if (!mic) {
            mediaBusy = true;
            var t = await acquire('audio');
            mediaBusy = false;
            if (!t) return;
            if (!cfg.isTeacher && !perm.mic) { t.enabled = false; return; }
        }
        setMic(!mic);
    }

    async function toggleCam() {
        if (!cfg.isTeacher && !perm.cam && !cam) { toast('Your camera is locked. The teacher has to allow it.'); return; }
        if (mediaBusy) return;
        if (!cam) {
            mediaBusy = true;
            var t = await acquire('video');
            mediaBusy = false;
            if (!t) return;
            if (!cfg.isTeacher && !perm.cam) { t.enabled = false; return; }
        }
        setCam(!cam);
    }

    function replaceVideoTrack(track) {
        Object.keys(peers).forEach(function (id) {
            var pc = peers[id].pc;
            var sender = pc.getSenders().find(function (s) { return s.track && s.track.kind === 'video'; });
            if (!sender) {
                var tr = pc.getTransceivers().find(function (t) { return t.receiver && t.receiver.track && t.receiver.track.kind === 'video'; });
                if (tr) sender = tr.sender;
            }
            if (sender) sender.replaceTrack(track).catch(function () { });
        });
    }

    async function toggleShare() {
        if (!cfg.isTeacher) return;
        if (sharing) { stopShare(); return; }
        if (!navigator.mediaDevices || !navigator.mediaDevices.getDisplayMedia) {
            setStatus('Screen sharing is not supported in this browser.');
            return;
        }
        try {
            screenStream = await navigator.mediaDevices.getDisplayMedia({ video: true });
        } catch (e) {
            return;
        }
        var track = screenStream.getVideoTracks()[0];
        track.onended = stopShare;
        sharing = true;
        replaceVideoTrack(track);
        if (tiles.self) { tiles.self.video.srcObject = screenStream; tiles.self.el.classList.add('sharing'); tiles.self.hasStream = true; refreshTile(tiles.self); }
        setTileState('self', mic, true);
        updateButtons();
    }

    function stopShare() {
        if (!sharing) return;
        sharing = false;
        if (screenStream) { screenStream.getTracks().forEach(function (t) { t.stop(); }); screenStream = null; }
        var camTrack = local && local.getVideoTracks()[0];
        replaceVideoTrack(camTrack || null);
        if (tiles.self) { tiles.self.video.srcObject = local; tiles.self.hasStream = !!camTrack; tiles.self.el.classList.remove('sharing'); }
        setTileState('self', mic, cam);
        updateButtons();
    }

    function limitBitrate(pc) {
        pc.getSenders().forEach(function (s) {
            if (s.track && s.track.kind === 'video') {
                try {
                    var p = s.getParameters();
                    if (!p.encodings || !p.encodings.length) p.encodings = [{}];
                    p.encodings[0].maxBitrate = cfg.isTeacher ? 700000 : 250000;
                    s.setParameters(p).catch(function () { });
                } catch (e) { }
            }
        });
    }

    function closePeer(id) {
        var e = peers[id];
        if (!e) return;
        try { e.pc.onicecandidate = null; e.pc.ontrack = null; e.pc.onconnectionstatechange = null; e.pc.close(); } catch (x) { }
        delete peers[id];
    }

    function createPeer(info) {
        closePeer(info.id);
        var pc = new RTCPeerConnection({ iceServers: cfg.iceServers });
        var entry = { info: info, pc: pc, pending: [], remoteSet: false, fallback: new MediaStream() };
        peers[info.id] = entry;
        var tile = makeTile(info.id, info.name, info.role, false);
        tile.msg.textContent = 'Connecting…';

        pc.onicecandidate = function (e) {
            if (e.candidate && conn && conn.state === 'Connected') {
                conn.invoke('Signal', info.id, 'candidate', JSON.stringify(e.candidate)).catch(function () { });
            }
        };

        pc.ontrack = function (e) {
            var stream = e.streams && e.streams[0];
            if (!stream) { entry.fallback.addTrack(e.track); stream = entry.fallback; }
            tile.video.srcObject = stream;
            tile.hasStream = true;
            if (roster[info.id]) { tile.cam = roster[info.id].cam !== false; tile.mic = roster[info.id].mic !== false; }
            refreshTile(tile);
            var p = tile.video.play();
            if (p && p.catch) p.catch(function () { });
        };

        pc.onconnectionstatechange = function () {
            var s = pc.connectionState;
            if (s === 'connected') {
                tile.msg.textContent = '';
                limitBitrate(pc);
            } else if (s === 'connecting') {
                tile.msg.textContent = 'Connecting…';
            } else if (s === 'disconnected') {
                tile.msg.textContent = 'Connection is weak…';
            } else if (s === 'failed') {
                tile.msg.textContent = 'Connection failed. Trying again…';
                if (!cfg.isTeacher && peers[info.id] === entry) {
                    setTimeout(function () { if (peers[info.id] === entry && roster[info.id]) callPeer(roster[info.id]); }, 2500);
                }
            }
        };

        return entry;
    }

    async function callPeer(info) {
        var entry = createPeer(info);
        var pc = entry.pc;
        pc.addTransceiver('audio', { direction: 'sendrecv', streams: [local] });
        pc.addTransceiver('video', { direction: 'sendrecv', streams: [local] });
        await attachLocal(pc);
        var offer = await pc.createOffer();
        await pc.setLocalDescription(offer);
        conn.invoke('Signal', info.id, 'offer', JSON.stringify(pc.localDescription)).catch(function () { });
    }

    async function flushPending(entry) {
        var list = entry.pending;
        entry.pending = [];
        for (var i = 0; i < list.length; i++) {
            try { await entry.pc.addIceCandidate(list[i]); } catch (e) { }
        }
    }

    async function onSignal(from, type, data) {
        var payload = JSON.parse(data);
        if (type === 'offer') {
            var info = roster[from] || { id: from, name: 'Student', role: 'Student' };
            var entry = createPeer(info);
            await entry.pc.setRemoteDescription(payload);
            entry.remoteSet = true;
            await attachLocal(entry.pc);
            await flushPending(entry);
            var answer = await entry.pc.createAnswer();
            await entry.pc.setLocalDescription(answer);
            conn.invoke('Signal', from, 'answer', JSON.stringify(entry.pc.localDescription)).catch(function () { });
        } else if (type === 'answer') {
            var e1 = peers[from];
            if (!e1) return;
            await e1.pc.setRemoteDescription(payload);
            e1.remoteSet = true;
            await flushPending(e1);
        } else if (type === 'candidate') {
            var e2 = peers[from];
            if (!e2) return;
            if (!e2.remoteSet) { e2.pending.push(payload); return; }
            try { await e2.pc.addIceCandidate(payload); } catch (e) { }
        }
    }

    function addChat(name, role, text, when) {
        var list = $('chatList');
        if (!list) return;
        var row = document.createElement('div');
        row.className = 'chat-row' + (role === 'Teacher' ? ' teacher' : '');
        var head = document.createElement('div');
        head.className = 'chat-head';
        var time = new Date(when);
        head.textContent = name + (role === 'Teacher' ? ' (Teacher)' : '') + ' · ' + time.getHours() + ':' + ('0' + time.getMinutes()).slice(-2);
        var body = document.createElement('div');
        body.textContent = text;
        row.appendChild(head);
        row.appendChild(body);
        list.appendChild(row);
        list.scrollTop = list.scrollHeight;
        if (!chatOpen) {
            unread++;
            var badge = $('chatBadge');
            if (badge) { badge.textContent = unread; badge.hidden = false; }
        }
    }

    function toggleChat() {
        chatOpen = !chatOpen;
        $('callChat').hidden = !chatOpen;
        $('call').classList.toggle('chat-open', chatOpen);
        if (chatOpen) {
            unread = 0;
            var badge = $('chatBadge');
            if (badge) badge.hidden = true;
            var input = $('chatInput');
            if (input) input.focus();
        }
    }

    function sendChat(e) {
        if (e) e.preventDefault();
        var input = $('chatInput');
        var text = input.value.trim();
        if (!text || !conn) return;
        input.value = '';
        conn.invoke('Chat', text).catch(function () { });
    }

    async function join() {
        var others = await conn.invoke('JoinRoom', cfg.sessionId);
        roster = {};
        others.forEach(function (p) { roster[p.id] = p; });
        updateCount();
        for (var i = 0; i < others.length; i++) {
            var p = others[i];
            if (cfg.isTeacher) {
                makeTile(p.id, p.name, p.role, false).msg.textContent = 'Connecting…';
                refreshPerm(p.id);
            } else if (p.role === 'Teacher') {
                await callPeer(p);
            }
        }
        sendState();
        setStatus(cfg.isTeacher ? (others.length === 0 ? 'Waiting for students to join…' : '') : (others.some(function (p) { return p.role === 'Teacher'; }) ? '' : 'Waiting for the teacher to start the class…'));
    }

    async function start(options) {
        if (started) return;
        started = true;
        cfg = options;
        mic = false;
        cam = false;
        perm = { mic: !!cfg.isTeacher, cam: !!cfg.isTeacher };
        hand = false;

        $('btnMic').addEventListener('click', toggleMic);
        $('btnCam').addEventListener('click', toggleCam);
        $('btnChat').addEventListener('click', toggleChat);
        $('chatForm').addEventListener('submit', sendChat);
        $('btnLeave').addEventListener('click', leave);
        var handBtn = $('btnHand');
        if (handBtn) { if (cfg.isTeacher) handBtn.hidden = true; else handBtn.addEventListener('click', toggleHand); }
        var muteAll = $('btnMuteAll');
        if (muteAll) { if (cfg.isTeacher) muteAll.addEventListener('click', function () { if (conn) conn.invoke('MuteAll').catch(function () { }); toast('Everyone is muted. Students need your permission to speak.'); }); else muteAll.hidden = true; }
        var share = $('btnShare');
        if (share) { if (cfg.isTeacher) share.addEventListener('click', toggleShare); else share.hidden = true; }
        window.addEventListener('beforeunload', cleanup);

        // everybody joins muted with the camera off; the browser is asked for the mic or camera
        // only when the person turns it on (and, for a student, after the teacher allows it)
        local = new MediaStream();
        mic = false;
        cam = false;
        var me = makeTile('self', cfg.name, cfg.isTeacher ? 'Teacher' : 'Student', true);
        me.video.srcObject = local;
        setTileState('self', mic, cam);
        updateButtons();
        updateCount();

        conn = new signalR.HubConnectionBuilder().withUrl('/hubs/class').withAutomaticReconnect([0, 1000, 3000, 6000, 10000]).build();

        conn.on('PeerJoined', function (p) {
            roster[p.id] = p;
            updateCount();
            if (cfg.isTeacher) {
                makeTile(p.id, p.name, p.role, false).msg.textContent = 'Connecting…';
                refreshPerm(p.id);
                setStatus('');
            } else if (p.role === 'Teacher') {
                setStatus('');
                callPeer(p);
            }
        });
        conn.on('PeerLeft', function (id) {
            delete roster[id];
            closePeer(id);
            removeTile(id);
            updateCount();
            if (!cfg.isTeacher && Object.keys(roster).filter(function (k) { return roster[k].role === 'Teacher'; }).length === 0) {
                setStatus('The teacher left the class.');
            }
        });
        conn.on('Signal', function (from, type, data) { onSignal(from, type, data).catch(function () { }); });
        conn.on('PeerState', function (id, m, c) {
            if (roster[id]) { roster[id].mic = m; roster[id].cam = c; }
            setTileState(id, m, c);
        });
        conn.on('Chat', addChat);
        conn.on('Permission', onPermission);
        conn.on('PeerPerm', function (id, m, c, h) {
            var r = roster[id];
            if (!r) return;
            var wasUp = !!r.hand;
            r.micAllowed = m;
            r.camAllowed = c;
            r.hand = h;
            refreshPerm(id);
            if (cfg.isTeacher && h && !wasUp) toast('✋ ' + r.name + ' raised a hand');
        });

        conn.onreconnecting(function () { setStatus('Connection lost. Reconnecting…'); });
        conn.onreconnected(async function () {
            Object.keys(peers).forEach(closePeer);
            Object.keys(tiles).forEach(function (id) { if (id !== 'self') removeTile(id); });
            roster = {};
            try { await join(); } catch (e) { setStatus('Could not rejoin the class. Please reload the page.'); }
        });
        conn.onclose(function () { setStatus('Disconnected from the class. Please reload the page.'); });

        try {
            await conn.start();
            await join();
        } catch (e) {
            var text = (e && e.message) ? e.message : 'Could not join the class.';
            var cut = text.indexOf('HubException:');
            setStatus(cut >= 0 ? text.substring(cut + 13).trim() : 'Could not join the class. Please reload the page.');
        }
    }

    function cleanup() {
        Object.keys(peers).forEach(closePeer);
        if (screenStream) screenStream.getTracks().forEach(function (t) { t.stop(); });
        if (local) local.getTracks().forEach(function (t) { t.stop(); });
        screenStream = null;
        local = null;
    }

    async function stop() {
        if (!started) return;
        started = false;
        window.removeEventListener('beforeunload', cleanup);
        cleanup();
        if (conn) {
            try { await conn.invoke('LeaveRoom'); } catch (e) { }
            try { await conn.stop(); } catch (e) { }
            conn = null;
        }
        Object.keys(tiles).forEach(removeTile);
        peers = {};
        roster = {};
    }

    async function leave() {
        await stop();
        window.location.href = '/classes';
    }

    return { start: start, stop: stop };
})();
