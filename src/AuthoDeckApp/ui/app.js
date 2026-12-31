// The window of AuthoDeck. C# keeps the state and sends all of it after every change, this page only shows it and passes clicks on.
const $ = (id) => document.getElementById(id);
const el = (tag, props = {}, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children.filter((c) => c != null)); return e; };
const mmss = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
const MOMENTS = {
  party: ['A whole night', 'Starts calm, builds to a peak and comes down again.'], 'warm-up': ['Warmup', 'Calm songs and long, smooth blends.'], build: ['Build-up', 'Every song has more energy than the one before.'],
  peak: ['Peak', 'The wildest songs, with drops and quick cuts.'], close: ['Closing', 'Comes down slowly to a calm end.'], off: ['Any', 'Only looks at how well the songs fit.'] };
const KEYS = { flat: 'b', sharp: '#' }, shortKey = (k) => k ? k.replace(/ (flat|sharp)/, (_, s) => KEYS[s]).replace(' major', '').replace(' minor', 'm') : '';

let state = null, making = false, open = null, shown = {};
const reset = () => { open = null; };
async function post(path, body) {
  try { const r = await fetch(path, { method: 'POST', body: body && JSON.stringify(body) }); return r.ok; } catch { return false; }
}

// ---- state from C#
new EventSource('/app/events').onmessage = (e) => { state = JSON.parse(e.data); heardAt = performance.now(); show(); watchPreview(); };

// Redraws a part only when its data changed, so that nothing jumps while a person reads or clicks.
function part(name, data, draw) { const s = JSON.stringify(data); if (shown[name] === s) return; shown[name] = s; draw(); }
function show() {
  const { job, set, problem, wishes } = state, form = making || !set;
  const { lesson } = state; $('lesson').hidden = !lesson; if (lesson) part('lesson', lesson, drawLesson); else { delete shown.lesson; stepNow = null; } document.body.classList.toggle('guiding', !!lesson);
  $('make').hidden = !!lesson || !form || (!set && !!job); $('set').hidden = !!lesson || form || !set; $('new').hidden = !!lesson || !set || making; $('back').hidden = !set;
  $('job').hidden = !job; if (job) { $('jobname').textContent = job.name; $('notes').replaceChildren(...job.notes.map((n) => el('li', { textContent: n, title: n }))); }
  $('problem').hidden = !problem; $('problem').firstElementChild.textContent = problem ?? '';
  part('form', [state.genres, wishes.genres, wishes.songs, wishes.energy, wishes.wordplay, wishes.liked], fillForm);
  $('likedhint').textContent = state.likes ? `Two songs that you liked together may meet again, mixed the same way. ${state.likes} liked so far.` : 'Press the heart next to a transition in a set to like it.';
  for (const [id, v] of [['volume', wishes.volume], ['calmvolume', wishes.calmVolume]]) if (document.activeElement !== $(id) || !sliding) $(id).value = Math.round(v * 100);
  part('outputs', [state.outputs, wishes.speakers, wishes.headphones], fillOutputs);
  $('last').hidden = !state.last; if (state.last) $('last').querySelector('p').textContent = state.last.join('\n');
  part('saved', state.saved, drawSaved); part('used', state.used, drawUsed); drawBreak();
  $('save').disabled = !!state.savedAs || !set; $('save').textContent = state.savedAs ? 'Saved' : 'Save set'; $('save').title = state.savedAs ?? '';
  if (set) part('set', [set, state.audition, open, !!job], drawSet);
  part('found', [state.sample && { ...state.sample, at: 0 }, set?.songs.map((s) => s.id)], drawFound); noSample();
  for (const b of document.querySelectorAll('[data-job]')) b.disabled = !!job;
  $('best').disabled = $('moment2').disabled = !!job; $('make').querySelector('.main').disabled = !!job; $('last').querySelector('button').disabled = !!job;
}

// ---- a new set
function fillForm() {
  const w = state.wishes;
  $('genres').replaceChildren(...state.genres.map((g) => el('label', {}, el('input', { type: 'checkbox', value: g, checked: w.genres.includes(g) }), el('span', { textContent: g }))));
  $('songs').value = w.songs; $('count').textContent = w.songs; $('wordplay').checked = w.wordplay; $('liked').checked = w.liked;
  for (const id of ['moment', 'moment2']) { $(id).replaceChildren(...state.moments.map((m) => el('option', { value: m, textContent: MOMENTS[m]?.[0] ?? m }))); $(id).value = w.energy; }
  hint();
}
const hint = () => { $('momenthint').textContent = MOMENTS[$('moment').value]?.[1] ?? ''; };
$('moment').onchange = hint; $('songs').oninput = () => { $('count').textContent = $('songs').value; };
$('make').onsubmit = async (e) => {
  e.preventDefault(); const genres = [...$('genres').querySelectorAll('input:checked')].map((i) => i.value);
  if (!genres.length) { $('genres').querySelector('input').focus(); return; }
  if (await post('/app/make', { genres, songs: +$('songs').value, energy: $('moment').value, wordplay: $('wordplay').checked, liked: $('liked').checked })) { making = false; open = null; show(); }
};
$('new').onclick = () => { making = true; show(); }; $('back').onclick = () => { making = false; show(); };
$('last').querySelector('button').onclick = () => post('/app/open-last'); $('cancel').onclick = () => post('/app/cancel');
$('problem').querySelector('button').onclick = () => post('/app/dismiss');

// ---- saved sets
function drawSaved() {
  $('saved').hidden = !state.saved.length;
  $('saved').querySelector('ul').replaceChildren(...state.saved.map((s) => {
    const open = el('button', { type: 'button', title: s.songs.join('\n'), onclick: async () => { if (await post('/app/open-saved', { id: s.id })) { making = false; reset(); show(); } } }, el('b', { textContent: s.name }), el('small', { textContent: `${s.songs.length} songs, ${mmss(s.seconds)}` })); open.dataset.job = '';
    const away = el('button', { type: 'button', className: 'quiet', textContent: 'Delete', ariaLabel: `Delete ${s.name}` });
    away.onclick = () => { if (away.dataset.sure) return post('/app/delete-saved', { id: s.id }); away.dataset.sure = 1; away.textContent = 'Really delete?'; away.onblur = () => { delete away.dataset.sure; away.textContent = 'Delete'; }; };
    return el('li', {}, open, away);
  }));
}
const naming = (on) => { $('naming').hidden = !on; if (on) { const d = new Date(); $('name').value = `Set of ${d.toLocaleDateString('en-GB', { day: 'numeric', month: 'long' })}, ${d.toTimeString().slice(0, 5)}`; nameHint(); $('name').focus(); $('name').select(); } };
const nameHint = () => { const same = state.saved.some((s) => s.name.toLowerCase() === $('name').value.trim().toLowerCase()); $('naming').querySelector('p').textContent = same ? 'This replaces the saved set with the same name.' : ''; };
$('save').onclick = () => naming($('naming').hidden); $('name').oninput = nameHint; $('naming').querySelector('[type=button]').onclick = () => naming(false);
$('naming').onsubmit = async (e) => { e.preventDefault(); if (await post('/app/save', { name: $('name').value })) naming(false); else $('name').focus(); };

// ---- what was used
const took = (s) => s < 10 ? `${s.toFixed(1)} s` : s < 100 ? `${Math.round(s)} s` : `${Math.round(s / 60)} min`;
function drawUsed() {
  const u = state.used; $('nothing').hidden = !!u.models.length; $('used').querySelector('table').hidden = !u.models.length;
  $('tokens').textContent = `Claude: ${u.tokens} tokens. AuthoDeck does not call Claude or any other paid AI.`;
  $('used').querySelector('tbody').replaceChildren(...u.models.map((m) => el('tr', {}, el('td', {}, el('b', { textContent: m.name }), el('small', { textContent: `${m.purpose}. ${m.licence} licence.` })), el('td', { textContent: m.runs }), el('td', { textContent: took(m.seconds) }))));
  $('songsused').textContent = `${u.songs} ${u.songs === 1 ? 'song' : 'songs'} streamed from Audius, ${Math.round(u.megabytes)} MB. Everything here counts from the moment you opened AuthoDeck. A song that was read before needs no model again.`;
}
$('usage').onclick = () => $('used').showModal();
$('used').onclick = (e) => { if (e.target === $('used')) $('used').close(); };

// ---- volume
let sliding = null;
for (const [id, name] of [['volume', 'all'], ['calmvolume', 'calm']]) {
  let last = 0, late; const send = () => { last = Date.now(); post('/app/volume', { [name]: $(id).value / 100 }); };
  $(id).oninput = () => { sliding = id; clearTimeout(late); if (Date.now() - last > 80) send(); else late = setTimeout(send, 80); };
  $(id).onchange = () => { clearTimeout(late); send(); setTimeout(() => { sliding = null; }, 300); };
}

// ---- background mode
let peek = false, was = false;
function drawBreak() {
  const b = state.pause, calm = b.calm, rest = b.on && !calm, active = b.on || b.wanted;
  if (!rest) peek = false; document.body.classList.toggle('ambient', rest && !peek); document.body.classList.toggle('resting', rest);
  $('break').textContent = calm ? `Warmup: ${b.wanted ? 'loading' : active ? 'on' : 'off'}` : b.on ? (b.waitsAt == null ? 'End the background' : 'Back to the set') : b.wanted ? 'Cancel background' : 'Background'; $('break').className = rest ? 'main' : 'quiet'; $('break').title = calm ? 'Plays quietly while no set plays, from the moment AuthoDeck opens' : 'Quiet music mixes itself while the set waits';
  $('break').onclick = () => calm ? post('/app/calm', { on: !active }) : post(active ? '/app/end-break' : '/app/break');
  $('showset').hidden = !rest || !state.set; $('showset').textContent = peek ? 'Hide the set' : 'Show the set'; $('showset').setAttribute('aria-pressed', peek);
  $('addsong').hidden = $('showset').hidden || peek; if (was !== rest) { was = rest; $('where').value = rest ? 'next' : 'end'; } // the break is the time to change what comes next
  $('waits').textContent = b.on ? (calm || b.waitsAt == null ? '' : `The set waits at ${mmss(b.waitsAt)}`) : b.wanted ? (calm ? (/^Audius/.test(b.note ?? '') ? 'Audius is slow' : '') : 'Getting the music ready') : ''; $('waits').title = b.wanted ? b.note ?? '' : '';
}
$('addsong').onclick = () => { peek = true; making = false; show(); $('words').scrollIntoView({ block: 'center' }); $('words').focus(); };
$('showset').onclick = () => { peek = !peek; drawBreak(); };
// The deck turns slowly to both sides, like a scene and not like a tool.
let turned = false;
setInterval(() => {
  const l = live(); if (!l?.room) return; const on = document.body.classList.contains('ambient'), { orbit, calm } = l.room, page = $('deck').contentDocument.documentElement;
  page.classList.toggle('ambient', on); if (on !== turned) { turned = on; if (!calm) { orbit.autoRotate = on; orbit.autoRotateSpeed = .35; } l.room.frame('deck'); }
  if (on && !calm) { const a = orbit.getAzimuthalAngle(); if (a > .55) orbit.autoRotateSpeed = Math.abs(orbit.autoRotateSpeed); else if (a < -.75) orbit.autoRotateSpeed = -Math.abs(orbit.autoRotateSpeed); }
}, 200);

// ---- the set
$('best').onclick = () => post('/app/best-order');
$('moment2').onchange = async () => { if (!await post('/app/energy', { energy: $('moment2').value })) $('moment2').value = state.wishes.energy; };

const resting = () => state.pause.on && !state.pause.calm;
const goTo = (beat) => { if (!resting()) post(`/seek?beat=${beat}`); }; // the background music has no songs in this list
const LANE = { 1: 12, 2: 40 }, COLOR = { 1: 'var(--d1)', 2: 'var(--d2)' };
const svg = (html, box) => { const t = document.createElement('template'); t.innerHTML = `<svg viewBox="${box}" preserveAspectRatio="none" aria-hidden="true">${html}</svg>`; return t.content.firstChild; };
const icon = (d) => svg(`<path d="${d}"/>`, '0 0 16 16');
const straight = (deck, first, last) => svg(`<path d="M${LANE[deck]} ${first ? 26 : 0}V${last ? 74 : 100}" stroke="${COLOR[deck]}" ${first || last ? 'stroke-linecap="round"' : ''}/>`, '0 0 52 100');
let cross = 0;
const crossing = (from, to) => { const id = `x${cross++}`; return svg(`<linearGradient id="${id}" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="0" y2="100"><stop offset=".35" stop-color="${COLOR[from]}"/><stop offset=".65" stop-color="${COLOR[to]}"/></linearGradient><path d="M${LANE[from]} 0C${LANE[from]} 60 ${LANE[to]} 40 ${LANE[to]} 100" stroke="url(#${id})"/>`, '0 0 52 100'); };

function drawSet() {
  const { songs, transitions, seconds } = state.set, ids = songs.map((s) => s.id), focus = document.activeElement?.dataset?.at;
  $('sum').textContent = `${songs.length} songs, ${mmss(seconds)}`;
  const move = (i, to) => { const next = [...ids]; next.splice(to, 0, next.splice(i, 1)[0]); post('/app/order', { ids: next }); };
  $('songs2').replaceChildren(...songs.flatMap((s, i) => {
    const edit = (label, d, act, off, at) => { const b = el('button', { onclick: act, title: label, ariaLabel: `${label}: ${s.title}` }, icon(d)); b.dataset.at = `${at}${s.id}`; if (off) b.disabled = true; else b.dataset.job = ''; return b; };
    const go = el('button', { onclick: () => goTo(i ? s.beat - 16 : 0), title: 'Go to this song' }, el('b', { textContent: s.title }), el('small', { textContent: s.artist }));
    const row = el('li', { className: 'song', draggable: !state.job }, straight(s.deck, i === 0, i === songs.length - 1), go,
      el('div', { className: 'facts', title: s.key ? `Key: ${s.key}${s.keySure ? '' : ', only a guess'}` : '' }, el('b', { textContent: `${s.bpm.toFixed(s.bpm % 1 > .05 && s.bpm % 1 < .95 ? 1 : 0)} BPM` }), [s.camelot ? s.camelot + (s.keySure ? '' : '?') : shortKey(s.key), `energy ${Math.round(s.energy)}`].filter(Boolean).join(', ')),
      el('div', { className: 'edit' }, edit('Move up', 'M8 13V3M4 7l4-4 4 4', () => move(i, i - 1), i === 0, 'up'), edit('Move down', 'M8 3v10M4 9l4 4 4-4', () => move(i, i + 1), i === songs.length - 1, 'dn'),
        edit('Remove', 'M4 4l8 8M12 4l-8 8', () => post('/app/order', { ids: ids.filter((x) => x !== s.id) }), songs.length < 3, 'rm')));
    row.dataset.song = i; drag(row, i, move);
    return i < transitions.length ? [row, joint(transitions[i], i, s, songs[i + 1])] : [row];
  }));
  if (focus) document.querySelector(`[data-at="${CSS.escape(focus)}"]`)?.focus(); now = null; follow();
}

let popped = null; // the heart that was just pressed
function joint(t, i, one, two) {
  const a = state.audition?.place === i ? state.audition : null, isOpen = open === i;
  const head = el('button', { ariaExpanded: isOpen, onclick: () => { open = isOpen ? null : i; if (state.audition) post('/app/close-versions'); show(); } }, el('strong', { textContent: t.name }), el('time', { textContent: mmss(t.at) }));
  if (t.picked) head.append(el('small', { textContent: 'Your choice' })); head.dataset.at = `t${i}`;
  const heart = el('button', { className: `heart${popped === i && t.liked ? ' pop' : ''}`, title: t.liked ? 'You liked this transition' : 'Like this transition', ariaLabel: `Like this transition: ${t.name}`, ariaPressed: t.liked, onclick: () => { popped = i; post('/app/like', { place: i, on: !t.liked }); } }, icon('M8 13.6C3.4 10.3 1.6 8 1.6 5.6 1.6 3.7 3 2.4 4.7 2.4 6.1 2.4 7.300 3.200 8 4.500 8.700 3.200 9.900 2.400 11.300 2.400 13 2.400 14.400 3.700 14.400 5.600 14.400 8 12.600 10.300 8 13.600Z'));
  heart.dataset.at = `l${i}`; if (popped === i) popped = null;
  const rest = straight(two.deck); rest.classList.add('rest'); // the crossing keeps its height, and a taller row goes on with a straight line
  const li = el('li', { className: 'joint' }, crossing(one.deck, two.deck), rest, el('span', { className: 'number', textContent: i + 1 }), head, heart); li.dataset.joint = i; // the same number as on the timeline of the deck
  if (!isOpen) return li;
  const more = el('div', { className: 'more' }), job = (props, at) => { const b = el('button', { className: 'quiet', ...props }); b.dataset.job = ''; b.dataset.at = at; return b; };
  if (!a) more.append(el('p', { textContent: t.reason }), el('div', { className: 'row' }, learnButton(i), el('button', { className: 'quiet', textContent: 'Go to it', onclick: () => goTo(Math.max(0, t.beat - 16)) }),
    job({ textContent: 'Try other versions', onclick: () => post('/app/offer', { place: i }) }, `o${i}`), t.picked ? job({ textContent: 'Let AuthoDeck choose', onclick: () => post('/app/release', { place: i }) }, `r${i}`) : null));
  else more.append(...a.versions.map((v, n) => {
    const on = a.hearing === n, hear = el('button', { className: 'quiet', textContent: on ? 'Stop' : `Listen, ${Math.round(v.seconds)} s`, onclick: () => post(on ? '/app/hush' : '/app/hear', on ? {} : { version: n }) }); hear.dataset.at = `h${n}`;
    const box = el('div', { className: 'version' }, el('h3', { textContent: v.name }, v.inUse || v.isNew ? el('em', { textContent: v.inUse ? 'in the set now' : 'new, nobody has judged it yet' }) : null), el('p', { textContent: v.reason }),
      el('div', { className: 'row' }, hear, job({ textContent: v.inUse ? 'Keep this one' : 'Use this one', onclick: () => post('/app/take', { version: n }) }, `u${n}`))); box.dataset.on = on; return box;
  }), el('div', { className: 'row' }, el('button', { className: 'quiet', textContent: 'Close versions', onclick: () => post('/app/close-versions') })));
  li.append(more); return li;
}
// C# does not announce that a preview came to its end.
let endTimer; const watchPreview = () => { clearTimeout(endTimer); const a = state?.audition; if (a?.hearing != null) endTimer = setTimeout(() => post('/app/hush'), a.versions[a.hearing].seconds * 1000 + 100); };

let dragged = null;
function drag(row, i, move) {
  row.ondragstart = (e) => { dragged = i; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', state.set.songs[i].title); row.classList.add('dragging'); };
  row.ondragend = () => { dragged = null; row.classList.remove('dragging'); };
  row.ondragover = (e) => { if (dragged === null || dragged === i) return; e.preventDefault(); const r = row.getBoundingClientRect(); row.dataset.over = e.clientY < r.top + r.height / 2 ? 'before' : 'after'; };
  row.ondragleave = () => delete row.dataset.over;
  row.ondrop = (e) => { e.preventDefault(); const after = row.dataset.over === 'after'; delete row.dataset.over; if (dragged === null) return; let to = i + (after ? 1 : 0); if (to > dragged) to--; if (to !== dragged) move(dragged, to); };
}

// ---- more songs
let typing, asked = 0, results = [];
const found = (...items) => $('found').replaceChildren(...items), say = (text) => { results = []; found(el('p', { textContent: text })); noSample(); };
const clearFound = () => { results = []; found(); noSample(); };
// A song in the headphones needs its Stop button in sight.
const noSample = () => { const s = state?.sample; if (s && (!results.some((r) => r.id === s.id) || $('set').hidden || document.body.classList.contains('ambient'))) post('/app/listen-stop'); };
$('words').oninput = () => { clearTimeout(typing); const words = $('words').value.trim(); if (words.length < 2) { asked++; clearFound(); return; } typing = setTimeout(() => search(words), 350); };
async function search(words) {
  const mine = ++asked; let list; try { const r = await fetch(`/app/search?words=${encodeURIComponent(words)}`); if (!r.ok) throw 0; list = await r.json(); } catch { if (mine === asked) say('Audius does not answer right now. Try again in a few minutes.'); return; }
  if (mine !== asked) return; if (!list.length) { say('No songs with these words. Try only the artist or only the title.'); return; }
  results = list.slice(0, 12); drawFound(); noSample();
}
let heardAt = 0, seeking = false; // when the last word about the place in the song came
const sampleNow = () => { const s = state.sample; return Math.min(s.seconds, s.at + (performance.now() - heardAt) / 1000); };
function drawFound() {
  if (!results.length) return; const focus = document.activeElement?.dataset?.at, sample = state.sample; seeking = false;
  found(...results.map((s) => {
    const has = state.set?.songs.some((x) => x.id === s.id), on = sample?.id === s.id, b = el('button', { title: has ? '' : 'Add this song to the set', onclick: async () => { if (await post('/app/add', { id: s.id, next: $('where').value === 'next' })) { $('words').value = ''; clearFound(); } } },
      el('span', {}, el('b', { textContent: s.title }), el('small', { textContent: [s.artist, s.genre].filter(Boolean).join(', ') })), el('small', { textContent: has ? 'in the set' : `${s.bpm ? `${Math.round(s.bpm)} BPM\n` : ''}${mmss(s.seconds)}` }));
    b.dataset.at = `f${s.id}`; if (has) b.disabled = true; else { b.dataset.job = ''; b.disabled = !!state.job; }
    const hear = el('button', { className: 'quiet', textContent: on ? 'Stop' : 'Listen', title: on ? '' : 'Hear it in the headphones first', ariaLabel: `${on ? 'Stop' : 'Listen to'} ${s.title}`, onclick: () => on ? post('/app/listen-stop') : post('/app/listen', { id: s.id }) }); hear.dataset.at = `q${s.id}`;
    const li = el('li', {}, b, hear); li.dataset.on = on; if (!on) return li;
    if (sample.loading) { li.append(el('p', { textContent: 'Loading the song' })); return li; }
    const place = el('input', { type: 'range', min: 0, max: Math.floor(sample.seconds), ariaLabel: 'Place in the song', oninput: () => { seeking = true; tick(); }, onchange: () => { seeking = false; post('/app/listen-from', { seconds: +place.value }); } }); place.id = 'place'; place.dataset.at = 'place'; place.value = sampleNow();
    li.append(el('div', { className: 'place' }, place, el('small', { id: 'placetime' })));
    if (sample.shared) li.append(el('p', { textContent: 'Speakers and headphones are the same output, so the other music waits until you stop.' })); return li;
  }));
  if (focus) $('found').querySelector(`[data-at="${CSS.escape(focus)}"]`)?.focus(); tick();
}
function tick() { const s = state?.sample, p = $('place'); if (!s || !p) return; if (!seeking) p.value = sampleNow(); $('placetime').textContent = `${mmss(+p.value)} of ${mmss(s.seconds)}`; }
setInterval(tick, 250);

// ---- outputs
function fillOutputs() {
  for (const id of ['speakers', 'headphones']) {
    const wanted = state.wishes[id], names = [...new Set(state.outputs)]; if (wanted && !names.includes(wanted)) names.push(wanted);
    $(id).replaceChildren(el('option', { value: '', textContent: 'Same as the Mac' }), ...names.map((n) => el('option', { value: n, textContent: state.outputs.includes(n) ? n : `${n} (not connected)` }))); $(id).value = wanted ?? '';
    if (!navigator.platform.startsWith('Mac')) $(id).options[0].textContent = 'Same as the computer';
    $(id).onchange = () => post('/app/outputs', { speakers: $('speakers').value || null, headphones: $('headphones').value || null });
  }
}
addEventListener('focus', () => post('/app/find-outputs')); // headphones may have been plugged in

// ---- guide mode: one transition, step by step
let stepNow = null;
function learnButton(place) {
  const b = el('button', { className: 'quiet strong', textContent: 'Show me how', title: 'Slows this transition down and explains every move', disabled: resting() });
  b.onclick = async () => { b.disabled = true; b.textContent = 'Getting it ready'; await post('/app/learn', { place }); b.disabled = false; b.textContent = 'Show me how'; }; return b;
}
const cap = (s) => s && s[0].toUpperCase() + s.slice(1), words = () => live()?.words;
// One line for each control of a step: which one, from where to where. A control that is used again and again gets one line for all of it.
function hows(moves) {
  const w = words(); if (!w) return []; const by = new Map(); for (const m of moves) by.set(m.control, [...(by.get(m.control) ?? []), m]);
  return [...by].map(([c, all]) => {
    const n = all.length, times = n > 1 ? `, ${n} times` : '';
    if (state.lesson?.helps.includes(c)) return `${w.name(c)}: the deck does this for you${times}`;
    if (c.endsWith('.jog')) return `${w.name(c)}: ${all[0].beats == null ? 'throw it back' : n > 1 ? `push and pull${times}` : all[0].beats > 0 ? 'push it forward' : 'pull it back'}`;
    if (/\.(pad\d|mode_\w+|loop_\w+|shift|play|cue|sync)$|^fx\.(on|select)$/.test(c)) return `${w.name(c)}: press${times}`;
    return n > 2 ? `${w.name(c)}: ${w.place(c, all[0].from)} to ${w.place(c, all[0].to)} and back${times}` : all.filter((m) => Math.abs(m.to - m.from) > .01).map(w.handling).join('. ');
  }).filter(Boolean);
}
const verdict = (s) => s >= .85 ? 'Right on' : s >= .5 ? 'Close' : 'Not yet';
const beats = (n) => { const x = Math.abs(n); return x < .95 ? `${x.toFixed(1)} beats` : x < 1.05 ? '1 beat' : `${+x.toFixed(1)} beats`; };
// What to do better, the worst first.
function advice(r) {
  const w = words(); if (!w) return []; const seen = new Set();
  return [...r.parts].sort((a, b) => a.score - b.score).filter((p) => p.score < .85 && !seen.has(p.control) && seen.add(p.control)).slice(0, 2).map((p) => {
    const say = []; if (p.missed) say.push('did not move here'); else { if (p.late != null && Math.abs(p.late) > .25) say.push(`${beats(p.late)} ${p.late > 0 ? 'late' : 'early'}`); if (p.reached != null && Math.abs(p.reached - p.target) > .06) say.push(`ended at ${w.place(p.control, p.reached)}, not at ${w.place(p.control, p.target)}`); }
    return `${w.name(p.control)}: ${say.join(', ') || (p.reached != null ? 'was there too early' : 'not quite this movement')}`;
  });
}
function drawLesson() {
  const l = state.lesson, focus = document.activeElement?.dataset?.at; if (!words()) { setTimeout(() => { delete shown.lesson; show(); }, 200); }
  $('ltitle').textContent = l.name; $('lsongs').textContent = `${l.songs[0]} into ${l.songs[1]}`; $('lsays').textContent = l.says; $('lsays').hidden = !l.says;
  $('speeds').replaceChildren(...l.speeds.map((s) => { const b = el('button', { textContent: `${s * 100}%`, ariaPressed: s === l.speed, title: s === 1 ? 'The real speed' : 'Slower, with the same pitch', onclick: () => post('/app/lesson-speed', { speed: s }) }); b.dataset.at = `s${s}`; return b; }));
  $('stops').checked = l.stops; $('stopshint').textContent = 'Go on with Play, the space bar or the move itself.'; $('handback').hidden = !l.practise;
  $('who').textContent = l.practise ? `You make the moves${l.controller ? `, also on the ${l.controller}` : ''}. White marks show where each control should be. The sound stays the finished mix.` : `The deck makes the moves. To make them yourself, hold the keys on the cards, drag a knob with the mouse${l.controller ? ` or use the ${l.controller}` : ', or connect a DDJ-FLX4 over USB'}.`;
  const done = l.steps.filter((s) => s.result).length; $('total').textContent = l.total == null ? '' : `${Math.round(l.total * 100)}% ${done === l.steps.length ? 'for the whole transition' : `after ${done} of ${l.steps.length} steps`}`;
  const list = l.controller ? l.off : l.before; $('setup').hidden = !list.length;
  $('setup').querySelector('h2').textContent = l.controller ? 'Set these first on your controller' : 'Already set when it begins'; $('setup').querySelector('ul').replaceChildren(...list.map((s) => el('li', { textContent: `${words()?.name(s.control) ?? s.control}: ${words()?.place(s.control, s.value) ?? ''}` })));
  $('steps').replaceChildren(...l.steps.map((s, i) => {
    const r = l.practise ? s.result : null, b = el('button', { title: 'Play from here', onclick: () => post('/app/lesson-step', { step: i }) }, el('span', { className: 'says', textContent: s.says.join(' ').replace(/\.{3} \.{3}/g, '... ') || 'Go on.' })); b.dataset.at = `p${i}`;
    if (r?.parts.length) b.append(el('strong', { textContent: verdict(r.score) }));
    const li = el('li', {}, el('span', { className: 'number', textContent: i + 1 }), b);
    li.append(el('div', { className: 'how' }, ...hows(s.moves).map((t) => el('p', { textContent: t })), s.why ? el('p', { className: 'why', textContent: s.why }) : null));
    if (r) { const a = advice(r); if (a.length) li.append(el('div', { className: 'advice' }, ...a.map((t) => el('p', { textContent: t })))); }
    if (l.waiting === i) li.append(el('p', { className: 'waits', textContent: 'Make this move, or press Play to let it go on.' })); return li;
  }));
  if (focus) document.querySelector(`[data-at="${CSS.escape(focus)}"]`)?.focus(); stepNow = null; markStep();
}
function markStep() {
  const l = state?.lesson, b = live()?.beat; if (!l || b == null) return; const i = l.waiting ?? l.steps.findLastIndex((s) => s.beat <= b + .05); if (i === stepNow) return; stepNow = i;
  [...$('steps').children].forEach((li, n) => li.setAttribute('aria-current', n === i)); const li = $('steps').children[i]; if (li && !$('side').matches(':hover')) li.scrollIntoView({ block: 'nearest' });
}
setInterval(markStep, 100);
$('leave').onclick = () => { post('/app/end-lesson'); }; // the deck page puts its earlier view back
$('handback').onclick = () => post('/app/practise', { on: false });
$('stops').onchange = () => post('/app/lesson-stops', { on: $('stops').checked });

// ---- where the mix is, read from the deck next door
let now = null; const live = () => { try { return $('deck').contentWindow.live; } catch { return null; } };
function follow() {
  if (state?.lesson) return; const beat = state && resting() ? state.pause.waitsAtBeat : live()?.beat; if (beat == null || !state?.set) return;
  const { songs, transitions } = state.set, t = transitions.findIndex((x, i) => beat >= x.beat && beat < Math.max(x.swap, x.beat + 8)), s = songs.findLastIndex((x) => beat >= x.beat), 
    deck = resting() ? -1 : (live()?.score?.jumps ?? []).findIndex((x) => x.getAttribute('aria-current') === 'true'), key = `${s}/${t}/${deck}`;
  if (key === now) return; now = key;
  for (const r of $('songs2').children) r.setAttribute('aria-current', r.dataset.song != null ? +r.dataset.song === s : +r.dataset.joint === t);
  document.querySelectorAll('#songs2 .number').forEach((n, i) => n.classList.toggle('on', i === deck)); // filled where the deck fills it
}
setInterval(follow, 250);
const ready = setInterval(() => { if (live()) { clearInterval(ready); live().room.frame('deck', true); } }, 100); // start with the whole deck in view
// In Practise the keys play the deck, wherever the last click was.
addEventListener('keydown', (e) => { if (!e.target.closest('input:not([type=checkbox]), select') && live()?.key(e, true)) e.preventDefault(); }); addEventListener('keyup', (e) => live()?.key(e, false)); addEventListener('blur', () => { if (document.activeElement !== $('deck')) live()?.letAll(); });
addEventListener('keydown', (e) => { if (e.key !== ' ' || e.target.closest('button, input, select')) return; e.preventDefault(); post(live()?.playing ? '/pause' : '/play'); });
