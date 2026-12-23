// Simulaciones y diagramas animados de la documentación. Sin dependencias.
// Cada componente se monta en un elemento [data-sim="…"], solo se anima mientras se ve en pantalla
// y, con «reducir movimiento», no arranca solo: espera a que se pulse Reproducir.
// Los números son de ejemplo (velocidades típicas), no medidas: lo que enseñan es el comportamiento.
(function () {
  'use strict';

  const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const t = (es, en) => `<span lang="es">${es}</span><span lang="en">${en}</span>`;
  const lang = () => document.documentElement.dataset.lang === 'en' ? 'en' : 'es';
  const nf = (n, d = 0) => n.toLocaleString(lang(), { maximumFractionDigits: d, minimumFractionDigits: d });
  const size = mb => mb >= 1000 ? `${nf(mb / 1000, 1)} GB` : `${nf(Math.round(mb))} MB`;
  const clock = s => s >= 60 ? `${Math.floor(s / 60)} min ${String(Math.round(s % 60)).padStart(2, '0')} s` : `${nf(s, 0)} s`;
  const pct = x => `${Math.max(0, Math.min(100, x * 100)).toFixed(3)}%`;
  const h = (html) => { const d = document.createElement('div'); d.innerHTML = html.trim(); return d.firstElementChild; };

  /**
   * Bucle de animación que solo corre con el componente en pantalla y en marcha.
   * step(dt) avanza el modelo dt segundos reales.
   */
  function animator(el, step, autoplay = !reduced) {
    let visible = false, running = false, playing = autoplay, last = 0;
    const frame = now => {
      const dt = Math.min(0.1, (now - last) / 1000);
      last = now;
      step(dt);
      if (visible && playing) requestAnimationFrame(frame); else running = false;
    };
    const kick = () => {
      if (running || !visible || !playing) return;
      running = true; last = performance.now(); requestAnimationFrame(frame);
    };
    if ('IntersectionObserver' in window)
      new IntersectionObserver(es => { visible = es[0].isIntersecting; kick(); }, { threshold: 0.15 }).observe(el);
    else { visible = true; }
    return {
      get playing() { return playing; },
      play() { playing = true; kick(); },
      pause() { playing = false; },
      kick,
    };
  }

  /** Botón Reproducir / Pausar la animación, siempre presente (también con movimiento reducido). */
  function playButton(anim, onChange) {
    const b = h(`<button type="button" class="sim-play"></button>`);
    const sync = () => {
      b.innerHTML = anim.playing ? `<span aria-hidden="true">❚❚</span>${t('Pausar animación', 'Pause animation')}`
                                 : `<span aria-hidden="true">▶</span>${t('Reproducir', 'Play')}`;
      b.setAttribute('aria-pressed', String(anim.playing));
    };
    b.addEventListener('click', () => { anim.playing ? anim.pause() : anim.play(); sync(); onChange?.(); });
    sync();
    return b;
  }

  // ── 1. Portada: un lector, muchos destinos, en vivo ────────────────────────────────────────
  function live(el) {
    const FILE = 500, FILES = 8, TOTAL = FILE * FILES, READ = 420, WINDOW = 512, SPEEDUP = 2.5;
    const presets = [
      { name: 'DISCO-A', es: 'externo · compartido', en: 'external · shared', speed: 210 },
      { name: 'DISCO-B', es: 'externo · compartido', en: 'external · shared', speed: 185 },
      { name: '\\\\NAS', es: 'red · compartido', en: 'network · shared', speed: 150 },
      { name: 'MEMORIA', es: 'memoria · lector propio', en: 'memory stick · own reader', speed: 55, iso: true },
    ];
    const extra = [
      { name: 'MEMORIA-2', es: 'memoria · lector propio', en: 'memory stick · own reader', speed: 42, iso: true },
      { name: 'DISCO-C', es: 'externo · compartido', en: 'external · shared', speed: 175 },
      { name: 'SD-CANON', es: 'tarjeta SD · lector propio', en: 'SD card · own reader', speed: 35, iso: true },
    ];
    let targets, R, rereads, isoReads, doneFor;

    el.classList.add('sim', 'sim-live');
    el.innerHTML = `
      <div class="sim-src">
        <div class="disk"><b>D:\\Series</b><small>${t('8 capítulos · 4 GB', '8 episodes · 4 GB')}</small></div>
        <div class="reader">
          <span>${t('Lector compartido', 'Shared reader')}</span>
          <div class="ram" role="meter" aria-valuemin="0" aria-valuemax="${WINDOW}"><i></i></div>
          <small class="ramtxt"></small>
        </div>
      </div>
      <div class="sim-rows" aria-live="off"></div>
      <div class="sim-ctl">
        <button type="button" data-act="pause"></button>
        <button type="button" data-act="unplug"></button>
        <button type="button" data-act="add">${t('Añadir destino', 'Add a target')}</button>
        <button type="button" data-act="reset">${t('Empezar de nuevo', 'Start over')}</button>
      </div>
      <p class="sim-foot"></p>`;
    const rows = el.querySelector('.sim-rows');
    const ram = el.querySelector('.ram i'), ramTxt = el.querySelector('.ramtxt'), meter = el.querySelector('.ram');
    const foot = el.querySelector('.sim-foot');
    const btn = a => el.querySelector(`[data-act="${a}"]`);

    function row(p) {
      const r = h(`<div class="row${p.iso ? ' iso' : ''}">
        <div class="nm"><b>${p.name}</b><small>${t(p.es, p.en)}</small></div>
        <div class="track"><i class="fill"></i><i class="part"></i></div>
        <div class="st"></div></div>`);
      rows.append(r);
      return { ...p, pos: 0, state: 'run', el: r, fill: r.querySelector('.fill'), part: r.querySelector('.part'), st: r.querySelector('.st'), lastFile: -1 };
    }

    function reset() {
      rows.innerHTML = '';
      targets = presets.map(row);
      extra.forEach(e => { e.used = false; });
      R = 0; rereads = 0; isoReads = 0; doneFor = 0;
      sync();
      render();
    }

    const slow = () => targets.find(x => x.name === 'DISCO-B');
    const nas = () => targets.find(x => x.name === '\\\\NAS');
    const fileStart = p => Math.min(TOTAL, Math.floor(p / FILE) * FILE);

    function sync() {
      const b = slow(), n = nas();
      btn('pause').innerHTML = b.state === 'paused' ? t('Reanudar DISCO-B', 'Resume DISCO-B') : t('Pausar DISCO-B', 'Pause DISCO-B');
      btn('unplug').innerHTML = n.state === 'gone' ? t('Volver a conectar \\\\NAS', 'Reconnect \\\\NAS') : t('Desconectar \\\\NAS', 'Disconnect \\\\NAS');
      btn('add').disabled = extra.every(e => e.used);
    }

    el.querySelector('.sim-ctl').addEventListener('click', e => {
      const a = e.target.closest('button')?.dataset.act;
      if (!a) return;
      if (a === 'pause') {
        const b = slow();
        // Un destino compartido que se pausa suelta el fichero en curso: lo copiará entero al seguir.
        if (b.state === 'paused') b.state = 'run'; else if (b.state === 'run') { b.state = 'paused'; b.pos = fileStart(b.pos); }
      }
      if (a === 'unplug') {
        const n = nas();
        if (n.state === 'gone') { n.state = 'run'; n.pos = fileStart(n.pos); }   // el .xpart se copia entero otra vez
        else if (n.state === 'run' || n.state === 'paused') { n.state = 'gone'; n.cut = n.pos; }
      }
      if (a === 'add') {
        const next = extra.find(x => !x.used);
        if (next) { next.used = true; targets.push(row(next)); }
      }
      if (a === 'reset') reset();
      doneFor = 0;
      sync();
      render();
      anim.kick();
    });

    function step(dt) {
      const s = dt * SPEEDUP;
      // El grupo del lector: compartidos en marcha que van con él (no los que vuelven muy atrás).
      const group = targets.filter(x => !x.iso && x.state === 'run' && x.pos >= R - WINDOW - FILE && x.pos < TOTAL);
      const floor = group.length ? Math.min(...group.map(x => x.pos)) : R;
      // Acotada: el lector no se adelanta más de la RAM de un destino al más lento del grupo.
      R = Math.min(TOTAL, R + READ * s, floor + WINDOW);
      for (const x of targets) {
        if (x.state !== 'run' || x.pos >= TOTAL) continue;
        if (x.iso) x.pos = Math.min(TOTAL, x.pos + x.speed * s);
        else if (group.includes(x)) x.pos = Math.min(R, x.pos + x.speed * s);
        else x.pos = Math.min(TOTAL, x.pos + x.speed * s);   // vuelve atrás: se le leen otra vez sus ficheros
        const f = Math.floor(Math.min(x.pos, TOTAL - 1) / FILE);
        if (f !== x.lastFile) {
          if (x.iso) isoReads++;
          else if (!group.includes(x) && x.lastFile >= 0 && x.pos < R - WINDOW) rereads++;
          x.lastFile = f;
        }
      }
      if (targets.every(x => x.pos >= TOTAL || x.state !== 'run')) {
        doneFor += dt;
        if (doneFor > 4 && targets.every(x => x.pos >= TOTAL)) reset();
      }
      render();
    }

    function render() {
      for (const x of targets) {
        const start = fileStart(x.pos);
        const shown = x.state === 'gone' ? fileStart(x.cut) : x.pos;
        x.fill.style.width = pct(shown / TOTAL);
        // Lo que quedó a medias al desconectar: un .xpart, nunca un fichero «copiado».
        if (x.state === 'gone') { x.part.style.left = pct(shown / TOTAL); x.part.style.width = pct((x.cut - shown) / TOTAL); }
        else x.part.style.width = '0%';
        x.el.dataset.state = x.pos >= TOTAL ? 'done' : x.state;
        const n = Math.min(FILES, Math.floor(start / FILE) + 1);
        const name = `e${String(n).padStart(2, '0')}.mkv`;
        x.st.innerHTML =
          x.pos >= TOTAL ? t(`Terminado · ${FILES}/${FILES}`, `Done · ${FILES}/${FILES}`)
          : x.state === 'paused' ? t('En pausa · no frena a nadie', 'Paused · holds nobody back')
          : x.state === 'gone' ? t(`Desconectado · ${name}.xpart espera, sin gastar reintentos`, `Disconnected · ${name}.xpart waits, no retries spent`)
          : `${name} · ${x.speed} MB/s`;
      }
      const group = targets.filter(x => !x.iso && x.state === 'run' && x.pos < TOTAL && x.pos >= R - WINDOW - FILE);
      const used = group.length ? Math.max(0, R - Math.min(...group.map(x => x.pos))) : 0;
      ram.style.width = pct(used / WINDOW);
      meter.setAttribute('aria-valuenow', String(Math.round(used)));
      ramTxt.innerHTML = t(`RAM ${size(used)} de ${size(WINDOW)}`, `RAM ${size(used)} of ${size(WINDOW)}`);
      const reads = Math.ceil(R / FILE) + rereads + isoReads;
      const naive = FILES * targets.length;
      foot.innerHTML = t(
        `Ficheros leídos del origen: <b>${reads}</b>. Copiando a cada destino por separado serían <b>${naive}</b>.`,
        `Files read from the source: <b>${reads}</b>. Copying to each target separately would take <b>${naive}</b>.`);
    }

    const anim = animator(el, step);
    el.append(playButton(anim));
    reset();
  }

  // ── 2. Carrera: copiador del sistema contra Xpress ──────────────────────────────────────────
  function race(el) {
    const FILE = 4000, READ = 400, WINDOW = 512, SPEEDUP = 9;
    const speeds = [180, 160, 140, 120];
    const names = ['DISCO-A', 'DISCO-B', 'DISCO-C', 'DISCO-D'];
    let sys, xp;

    el.classList.add('sim', 'sim-race');
    const side = (cls, es, en, ses, sen) => `
      <section class="lane-set ${cls}">
        <header><b>${t(es, en)}</b><small>${t(ses, sen)}</small></header>
        ${names.map(n => `<div class="row"><span>${n}</span><div class="track"><i class="fill"></i></div></div>`).join('')}
        <dl><div><dt>${t('Tiempo', 'Time')}</dt><dd class="time">0 s</dd></div>
            <div><dt>${t('Leído del origen', 'Read from source')}</dt><dd class="read">0 MB</dd></div></dl>
      </section>`;
    el.innerHTML = `
      <div class="race-grid">
        ${side('sys', 'Copiador del sistema', 'System copier', 'un destino tras otro; lee el fichero cada vez', 'one target after another; reads the file each time')}
        ${side('xp', 'Xpress', 'Xpress', 'todos a la vez; una sola lectura', 'all at once; a single read')}
      </div>
      <div class="sim-ctl"><button type="button" data-act="go"></button>
        <span class="sim-cap">${t('Una temporada de 4 GB a cuatro discos de 120 a 180 MB/s.', 'A 4 GB season to four disks at 120 to 180 MB/s.')}</span></div>`;
    const sets = { sys: el.querySelector('.sys'), xp: el.querySelector('.xp') };
    const go = el.querySelector('[data-act="go"]');

    function reset() {
      sys = { pos: speeds.map(() => 0), i: 0, time: 0, read: 0, done: false };
      xp = { pos: speeds.map(() => 0), R: 0, time: 0, done: false };
      render();
    }

    function step(dt) {
      const s = dt * SPEEDUP;
      if (!sys.done) {
        sys.time += s;
        const rate = Math.min(READ, speeds[sys.i]);
        const add = Math.min(rate * s, FILE - sys.pos[sys.i]);
        sys.pos[sys.i] += add; sys.read += add;
        if (sys.pos[sys.i] >= FILE) { sys.i++; if (sys.i === speeds.length) sys.done = true; }
      }
      if (!xp.done) {
        xp.time += s;
        const floor = Math.min(...xp.pos.filter(p => p < FILE), FILE);
        xp.R = Math.min(FILE, xp.R + READ * s, floor + WINDOW);
        xp.pos = xp.pos.map((p, i) => Math.min(xp.R, p + speeds[i] * s));
        if (xp.pos.every(p => p >= FILE)) xp.done = true;
      }
      render();
      if (sys.done && xp.done) { anim.pause(); syncGo(); }
    }

    function render() {
      const paint = (set, pos, time, read, done) => {
        set.querySelectorAll('.fill').forEach((f, i) => { f.style.width = pct(pos[i] / FILE); });
        set.querySelector('.time').textContent = clock(time);
        set.querySelector('.read').textContent = size(read);
        set.classList.toggle('done', done);
      };
      paint(sets.sys, sys.pos, sys.time, sys.read, sys.done);
      paint(sets.xp, xp.pos, xp.time, xp.R, xp.done);
    }

    const syncGo = () => {
      const finished = sys.done && xp.done;
      go.innerHTML = anim.playing ? t('Pausar', 'Pause') : finished ? t('Otra vez', 'Run again') : sys.time > 0 ? t('Seguir', 'Continue') : t('Empezar la carrera', 'Start the race');
    };
    go.addEventListener('click', () => {
      if (anim.playing) anim.pause();
      else { if (sys.done && xp.done) reset(); anim.play(); }
      syncGo();
    });

    const anim = animator(el, step);
    reset();
    syncGo();
  }

  // ── 3. Escritura segura: .xpart → volcar → verificar → renombrar ───────────────────────────
  function xpart(el) {
    el.classList.add('sim', 'sim-xpart');
    const steps = [['Escribe', 'Write'], ['Vuelca', 'Flush'], ['Verifica', 'Verify'], ['Renombra', 'Rename']];
    el.innerHTML = `
      <div class="file"><span class="ic" aria-hidden="true"></span><b class="nm"></b><div class="track"><i class="fill"></i></div></div>
      <ol class="stages">${steps.map(([es, en]) => `<li>${t(es, en)}</li>`).join('')}</ol>
      <p class="sim-msg" aria-live="polite"></p>
      <div class="sim-ctl"><button type="button" data-act="cut">${t('Desenchufar a mitad', 'Unplug halfway')}</button></div>`;
    const nm = el.querySelector('.nm'), fill = el.querySelector('.fill'), msg = el.querySelector('.sim-msg');
    const lis = el.querySelectorAll('.stages li');
    let p = 0, cut = 0;

    function step(dt) {
      if (cut > 0) { cut += dt; if (cut > 3.2) { cut = 0; p = 0; } render(); return; }
      p += dt / 6;
      if (p > 1.25) p = 0;
      render();
    }
    function render() {
      const write = Math.min(1, p / 0.62);
      const stage = cut ? 0 : p < 0.62 ? 0 : p < 0.74 ? 1 : p < 0.86 ? 2 : 3;
      const final = !cut && p >= 0.86;
      const base = lang() === 'en' ? 'Episode 05.mkv' : 'Capítulo 05.mkv';
      nm.textContent = final ? base : `${base}.xpart`;
      el.dataset.state = cut ? 'cut' : final ? 'final' : 'writing';
      fill.style.width = pct(write);
      lis.forEach((li, i) => { li.classList.toggle('on', i === stage && !cut); li.classList.toggle('past', !cut && i < stage); });
      msg.innerHTML = cut
        ? t('Se cortó: queda el <code>.xpart</code>, que nunca parece copiado. Al volver, el fichero se copia entero.', 'Cut off: the <code>.xpart</code> stays and never looks copied. When the device returns, the file is copied whole.')
        : final ? t('Completo y verificado: solo ahora tiene su nombre final.', 'Complete and verified: only now does it get its final name.')
        : t('Mientras se copia, el nombre lleva <code>.xpart</code>.', 'While copying, the name carries <code>.xpart</code>.');
    }
    el.querySelector('[data-act="cut"]').addEventListener('click', () => {
      if (!cut) { if (p >= 0.62) p = 0.35; cut = 0.001; render(); anim.kick(); }
    });
    const anim = animator(el, step);
    el.append(playButton(anim));
    render();
  }

  // ── 4. Red: se cae el NAS, espera sin gastar reintentos; sin búfer rechazado → con búfer ───
  function network(el) {
    const LEN = 16;
    const script = [
      [0, 'ok', 'Copiando a \\\\NAS\\Series', 'Copying to \\\\NAS\\Series'],
      [3, 'bad', 'Se corta la red: el destino queda desconectado. Reintentos gastados: 0.', 'The network drops: the target is disconnected. Retries spent: 0.'],
      [4.2, 'mute', 'Se comprueba cada pocos segundos si vuelve; los demás destinos siguen.', 'It checks every few seconds whether it is back; other targets keep going.'],
      [7, 'ok', 'Vuelve la red: sigue solo. El fichero que se cortó se copia entero.', 'The network is back: it resumes by itself. The interrupted file is copied whole.'],
      [10.5, 'warn', 'El NAS no admite escribir sin búfer: falla claro, sin reintentos inútiles.', 'The NAS does not accept unbuffered writes: a clear failure, no pointless retries.'],
      [11.3, 'acc', 'La app lo pasa a «con búfer» y reintenta lo fallado.', 'The app switches it to buffered and retries what failed.'],
      [14.6, 'ok', 'Terminado: todo copiado y verificado.', 'Done: everything copied and verified.'],
    ];
    el.classList.add('sim', 'sim-net');
    el.innerHTML = `
      <div class="row"><div class="nm"><b>\\\\NAS\\Series</b><small class="mode"></small></div>
        <div class="track"><i class="fill"></i><i class="part"></i></div><div class="st"></div></div>
      <div class="tl" aria-hidden="true"><i class="now"></i>${script.map(([at, lv]) => `<b class="${lv}" style="left:${pct(at / LEN)}"></b>`).join('')}</div>
      <ol class="log" aria-live="polite"></ol>`;
    const fill = el.querySelector('.fill'), part = el.querySelector('.part'), st = el.querySelector('.st');
    const mode = el.querySelector('.mode'), now = el.querySelector('.now'), log = el.querySelector('.log');
    let time = 0, shown = 0;

    // Progreso del destino según el guion.
    const progress = s => s < 3 ? s / 3 * 0.34 : s < 7 ? 0.34 : s < 10.5 ? 0.25 + (s - 7) / 3.5 * 0.4 : s < 11.3 ? 0.65 : Math.min(1, 0.6 + (s - 11.3) / 3.3 * 0.4);
    function step(dt) {
      time += dt;
      if (time > LEN + 2) { time = 0; shown = 0; log.innerHTML = ''; }
      render();
    }
    function render() {
      const s = Math.min(time, LEN);
      const down = s >= 3 && s < 7;
      fill.style.width = pct(down ? 0.25 : progress(s));
      part.style.left = pct(0.25); part.style.width = down ? pct(0.09) : '0%';
      el.dataset.state = down ? 'gone' : s >= 10.5 && s < 11.3 ? 'failed' : s >= 14.6 ? 'done' : 'run';
      mode.innerHTML = s >= 11.3 ? t('red · con búfer', 'network · buffered') : t('red · sin búfer', 'network · unbuffered');
      st.innerHTML = down ? t('Desconectado · esperando', 'Disconnected · waiting')
        : s >= 14.6 ? t('Terminado', 'Done') : s >= 10.5 && s < 11.3 ? t('Fallido · sin reintentos', 'Failed · no retries') : t('Copiando', 'Copying');
      now.style.left = pct(s / LEN);
      while (shown < script.length && script[shown][0] <= s) {
        const [at, lv, es, en] = script[shown++];
        log.append(h(`<li class="${lv}"><time>${nf(at, 1)} s</time>${t(es, en)}</li>`));
      }
    }
    const anim = animator(el, step);
    el.append(playButton(anim));
    if (!anim.playing) { time = LEN; render(); }   // con movimiento reducido: el guion entero, quieto
    else render();
  }

  const mounts = { live, race, xpart, network };
  document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('[data-sim]').forEach(el => mounts[el.dataset.sim]?.(el));
  });
})();
