'use strict';
const $ = s => document.querySelector(s);
const esc = s => String(s).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
const size = b => b < 2 ** 30 ? Math.max(1, Math.round(b / 2 ** 20)) + ' MB' : gb(b);
const gb = b => (b / 2 ** 30).toLocaleString('pt-BR', { maximumFractionDigits: 1 }) + ' GB';

// ---- conversa com o programa ----
let seq = 0;
const waiting = new Map();
const call = (m, a = {}) => new Promise((ok, no) => {
  waiting.set(++seq, { ok, no });
  chrome.webview.postMessage({ id: seq, m, a });
});
chrome.webview.addEventListener('message', ({ data }) => {
  if (data.ev === 'step') return onStep(data);
  if (data.ev === 'drives') return S && !S.job.kind && refresh().then(() => scan());
  if (data.ev === 'ending') { const r = running(); if (r) { modal()?.close(); S.job.ending = true; select(r.id); draw(); toast(`Finalizando ${r.name}`, true); } return; }
  if (data.ev === 'pad') { if (S) { S.pad.on = data.on; S.pad.charge = data.charge; draw(); } return; }
  if (data.ev === 'phone') { if (S) { if (data.phone.on && !S.phone.on) toast(`${data.phone.on} conectado`, true); S.phone = data.phone; redrawNear(PHONE); } return; }
  if (data.ev === 'near') { if (nearby?.on) { nearby.list = [...nearby.list.filter(d => d.id !== data.id), data]; draw(); } return; }
  if (data.ev === 'charge') { if (S) { S.pad.charge = data.charge; draw(); if (low() && !S.job.live) toast(`A bateria do controle está ${data.charge ? 'baixa' : 'acabando'}. Troque as pilhas ou ligue o cabo.`); } return; }
  if (data.ev === 'cloud') { if (S) { S.cloud = data.id; draw(); target()?.focus({ preventScroll: true }); } return; } // ao trocar de página, o Windows leva o foco para o primeiro botão
  if (data.ev === 'update') { getting = data.pct; return drawNews(); }
  if (data.ev === 'vet') { vetted = data; return drawVet(); }
  if (data.ev === 'big') { if (S) { S.big = data.on; draw(); } return; }
  if (data.ev === 'error') { if (S) { S.job.ending = false; draw(); } return toast(data.text); }
  if (data.ev === 'over') return S && refresh(); // no sistema: o jogo fechou, e esta página pode ter aberto no meio dele
  if (data.ev === 'moved') return toast(data.text, true);
  const w = waiting.get(data.id);
  waiting.delete(data.id);
  data.error ? w.no(Error(data.error)) : w.ok(data.data);
});

let S, gameId = localStorage.game, sheet = '', live = {}; // live = etapas em andamento, por jogo
const shown = el => el.checkVisibility({ visibilityProperty: true });
const game = () => S.games.find(g => g.id === gameId) ?? S.games[0];
const profileOf = g => S.profiles.find(p => p.id === g.profileId) ?? S.profiles[0];
const value = (p, key) => p.values[key] ?? S.settings.find(s => s.key === key).options[0].v;
const label = (p, key) => S.settings.find(s => s.key === key).options.find(o => o.v === value(p, key))?.label ?? '';
const newDriver = g => g.lastDriver && g.lastDriver !== S.gpu.driver;
const playing = () => S.job.kind === 'play' && !S.job.live; // preparando: a tela é só do jogo que vai abrir
const running = () => S.job.live && S.games.find(g => g.id === S.job.game); // aberto: dá para passear pelos outros

let vetted; // até onde foi a conferência antecipada dos arquivos, e de que jogo
const vetText = () => vetted?.game === game()?.id && vetted.pct < 1 ? `Adiantando a abertura: ${Math.floor(vetted.pct * 100)}%. Esperar terminar faz o jogo abrir mais rápido.` : '';
function drawVet() { const v = $('#vet'); if (v) v.textContent = vetText(); } // só o texto: redesenhar a cada aviso perderia cliques
let crowd; // quem ocupa a memória, quando sobra pouca
async function count() {
  if (!S || S.job.kind === 'play') return;
  const ids = () => crowd?.apps.map(a => a.id).join(), before = ids();
  crowd = await call('crowd');
  if (ids() !== before) draw(); // só redesenha se mudou: redesenhar no meio de um clique o perderia
}
addEventListener('focus', count); // de volta ao launcher, algo pode ter sido aberto ou fechado
let looked; // quando procurou versão nova
async function look() { looked = Date.now(); newer = await call('newer'); drawNews(); }
addEventListener('focus', () => { if (S && S.job.kind === '' && getting == null && Date.now() - looked > 6 * 36e5) look(); }); // o launcher pode ficar dias aberto
const list = names => new Intl.ListFormat('pt-BR').format(names.length > 4 ? [...names.slice(0, 3), `mais ${names.length - 3}`] : names);
let scanned = 0, scanning, again; // quando procurou jogos novos nas pastas, e se foi a pessoa que pediu
async function scan(hand) {
  if (S.job.kind || scanning) return;
  scanned = Date.now();
  scanning = hand;
  drawNews();
  const r = await call('scan').catch(e => hand && toast(e.message)); // sozinho, falha calado: a tela já avisa do disco
  scanning = false;
  drawNews();
  if (!r) return;
  clearTimeout(again);
  if (r.arriving.length) again = setTimeout(scan, 6e4);
  if (r.state) { S = r.state; draw(); return arrived(S.games.filter(g => r.added.includes(g.id)), hand && !S.job.kind && !modal()); } // a procura pode terminar com a pessoa já em outra coisa
  if (!hand) return;
  if (r.arriving.length) toast(`${list(r.arriving)} ainda ${r.arriving.length > 1 ? 'estão chegando ao disco. Entram' : 'está chegando ao disco. Entra'} na lista ao terminar.`, true);
  else if (r.away.length) toast(`Não consegui ler ${list(r.away)}. Confira se o HD está conectado.`);
  else if (!r.shelves.length) actions.add();
  else toast(`Nenhum jogo novo em ${list(r.shelves)}.`, true);
}
addEventListener('focus', () => S && Date.now() - scanned > 3e4 && scan()); // de volta ao launcher, um jogo pode ter acabado de chegar
let newer, getting; // versão nova no GitHub, e quanto dela já baixou
function drawNews() {
  const b = $('#news'), busy = getting != null, find = $('#scan');
  find.hidden = !S.games.length || S.job.kind === 'play';
  $('#gear').hidden = S.job.kind === 'play';
  find.disabled = S.job.kind === 'copy';
  find.textContent = scanning ? 'Procurando' : 'Atualizar lista';
  b.hidden = !newer || S.job.kind === 'play';
  b.disabled = busy;
  if (newer) b.textContent = busy ? getting < .99 ? `Baixando ${Math.floor(getting * 100)}%` : 'Instalando' : `${newer.auto ? 'Atualizar para' : 'Baixar'} ${newer.version}`;
}

let toastTimer;
function toast(text, good) {
  const t = $('#toast');
  t.togglePopover(false);
  t.togglePopover(true); // reabrir põe o aviso na frente de um modal
  t.className = good ? 'good' : '';
  t.textContent = text;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.togglePopover(false), 7000);
}
async function act(m, a, done) {
  try {
    const r = await call(m, a);
    if (r) S = r;
    if (done) toast(done, true);
  } catch (e) { if (e.message !== 'Cancelado') toast(e.message); S = await call('state'); }
  draw();
}
async function refresh() { S = await call('state'); draw(); }
// true, false ou, se a pessoa só fechar a pergunta, undefined
function ask(text, yes, no = 'Voltar') {
  const d = $('#ask'), id = gameId;
  d.querySelector('p').textContent = text;
  d.querySelector('[value=yes]').textContent = yes;
  d.querySelector('[value=no]').textContent = no;
  d.returnValue = '';
  d.showModal();
  return new Promise(r => d.onclose = () => {
    // o navegador devolve o foco à lâmina de antes, e o foco escolhe o jogo
    if (!sheet && document.activeElement.closest('#track')) { select(id); target()?.focus({ preventScroll: true }); }
    r(d.returnValue ? d.returnValue === 'yes' : undefined);
  });
}
$('#ask').onclick = e => e.target.value && $('#ask').close(e.target.value);

// ---- artes: pedidas uma vez por jogo ----
const art = {};
let soon;
function want(g, key, make) {
  const a = art[g.id] ??= {};
  if (!(key in a)) {
    a[key] = null;
    // várias artes chegam juntas: um redesenho serve para todas
    make().catch(() => null).then(r => { if (art[g.id] === a) { a[key] = r || false; clearTimeout(soon); soon = setTimeout(draw, 30); } }); // null: buscando; false: não tem
  }
  return a[key];
}
async function picture(g, kind) {
  const src = await call('art', { game: g.id, kind });
  if (src) await Object.assign(new Image(), { src }).decode();
  return src;
}
const cover = g => want(g, 'cover', () => picture(g, 'cover'));
const hero = g => want(g, 'hero', () => picture(g, 'hero'));
const logo = g => want(g, 'logo', () => picture(g, 'logo'));
const icon = g => want(g, 'icon', () => call('icon', { game: g.id }));

// ---- controle: cada botão desenhado como no Xbox One S, e aceso enquanto está apertado ----
// Um genérico fora do modo Xbox chega sem a ordem padrão. Com 13 botões ou mais, vale a ordem que o Android exige dos controles; com menos, a dos antigos de PC.
// shortcut: dois modelos de ordem, sem tela para a pessoa remapear; criar uma se aparecer controle com outra ordem.
const known = p => {
  if (!p || p.mapping) return p;
  const none = { pressed: false, value: 0 }, from = p.buttons.length > 12 ? [0, 1, 3, 4, 6, 7, 8, 9, 10, 11, 13, 14] : [1, 2, 0, 3, 4, 5, 6, 7, 8, 9, 10, 11];
  const turn = ((p.axes[9] ?? 9) + 1) * 3.5, at = Math.round(turn), hat = Math.abs(turn - at) < .1 && at >= 0 && at < 8 ? at : -9; // direcional: 0 é para cima, de 45 em 45 graus
  const dir = (...ok) => ok.includes(hat) ? { pressed: true, value: 1 } : none;
  return { id: p.id, axes: [p.axes[0] ?? 0, p.axes[1] ?? 0, p.axes[2] ?? 0, p.axes[5] ?? p.axes[3] ?? 0],
    buttons: [...from.map(i => p.buttons[i] ?? none), dir(7, 0, 1), dir(3, 4, 5), dir(5, 6, 7), dir(1, 2, 3), (p.buttons.length > 12 && p.buttons[12]) || none] };
};
const pad = () => { const all = navigator.getGamepads().filter(p => p?.connected); return known(all.find(p => p.mapping) ?? all[0]); };
let nearby = null; // procura por Bluetooth: { on, list, join }
const PHONE = '[data-act=phonePair], [data-act=phoneStop]';
// o botão apertado some da ficha: quem está no controle continua nesta parte, e não no topo
const redrawNear = (here = '[data-act=join], [data-act^=near]') => {
  const was = document.activeElement.matches(here);
  draw();
  if (was && !document.activeElement.matches(here)) $('#sheet').querySelector(here)?.focus();
};
$('#sheet').addEventListener('close', () => { if (nearby && !nearby.join) { call('nearOff'); nearby = null; } });
const low = () => S.pad.charge === 0 || S.pad.charge === 1;
const padText = () => !padOn() ? 'Desligado' : ['Bateria no fim', 'Bateria baixa', 'Bateria média', 'Bateria cheia', 'Por cabo'][S.pad.charge] ?? 'Conectado';
const padOn = () => S?.pad.on || !!pad(); // o navegador só mostra o controle depois do primeiro botão
const BUTTONS = ['A', 'B', 'X', 'Y', 'LB', 'RB', 'LT', 'RT', 'Exibir', 'Menu', 'Analógico esquerdo', 'Analógico direito', 'Cima', 'Baixo', 'Esquerda', 'Direita', 'Xbox'];
const XMARK = '<path class="x" d="M7.6 7.9c2.6 1.3 6.6 5.6 8.4 9M16.4 7.9c-2.6 1.3-6.6 5.6-8.4 9"/>';
const SHAPES = {
  4: '<path class="cap" d="M2 17V11.5C2 8.5 4.5 7 8 7h18v10z"/><text x="14.5" y="15.6">LB</text>', 5: '<path class="cap" d="M28 17v-5.5C28 8.5 25.5 7 22 7H4v10z"/><text x="15.5" y="15.6">RB</text>',
  8: '<circle class="cap" cx="12" cy="12" r="10.5"/><path class="line" d="M7.5 8h6v5.5h-6zM10.5 13.5V16h6v-5.5h-3"/>', 9: '<circle class="cap" cx="12" cy="12" r="10.5"/><path class="line" d="M7.5 8.5h9M7.5 12h9M7.5 15.5h9"/>',
  16: `<circle class="cap" cx="12" cy="12" r="10.5"/>${XMARK}`,
};
const CROSS = 'M9 2.5h6V9h6.5v6H15v6.5H9V15H2.5V9H9z', ARMS = { 12: 'M9.5 3h5v6h-5z', 13: 'M9.5 15h5v6h-5z', 14: 'M3 9.5h6v5H3z', 15: 'M15 9.5h6v5h-6z' };
const key = i => `<svg class="key" data-b="${i}" viewBox="${i === 4 || i === 5 ? '1 6 28 12' : '0 0 24 24'}" role="img" aria-label="${BUTTONS[i]}">${SHAPES[i] ?? (ARMS[i] ? `<path class="cap" d="${CROSS}"/><path class="arm" d="${ARMS[i]}"/>` : `<circle class="cap" cx="12" cy="12" r="10.5"/><text x="12" y="16.8">${BUTTONS[i]}</text>`)}</svg>`;

// o que cada botão faz agora: muda com a tela e com o que está em foco
function hints() {
  const g = game(), f = document.activeElement, r = running();
  if ($('#ask').open) return [[[0], $(`#ask [value=${f?.value === 'no' ? 'no' : 'yes'}]`).textContent], [[1], 'Voltar']];
  if ($('#pick').open) return [[[0], 'Escolher'], [[1], 'Voltar']];
  if ($('#cloud').open) return [[[0], f?.dataset.act === 'stream' ? S.cloud ? 'Voltar ao jogo' : 'Abrir' : 'Escolher'], [[1], 'Voltar']];
  if (sheet) return [[[0], f?.matches('input') ? 'Escrever' : 'Escolher'], [[1], 'Voltar'], [[4, 5], 'Trocar de seção']];
  if (!g) return [[[0], f?.matches('.btn, .play') ? f.textContent : 'Escolher'], [[2], 'Ajustes']];
  if (playing()) return $('.play:enabled') ? [[[0], 'Pular e abrir']] : [];
  if (S.job.ending && r === g) return [[[4, 5], 'Passar jogos']];
  const on = f?.dataset ?? {}, a = on.act === 'add' ? 'Adicionar jogos' : on.act === 'cloud' ? 'Jogos em nuvem' : on.act === 'scan' ? 'Atualizar lista' : on.sheet || on.act === 'settings' ? 'Abrir' : on.act === 'upgrade' ? 'Atualizar' : on.seg ? 'Escolher perfil' : on.act === 'end' ? 'Finalizar jogo' : r === g ? 'Voltar ao jogo' : g.found ? 'Jogar' : 'Apontar pasta';
  return [[[0], a], ...(r === g ? [[[1], 'Finalizar jogo']] : [...(S.os ? [] : [[[3], 'Trocar perfil']])]), [[2], 'Ajustes'], [[4, 5], 'Passar jogos'], ...(S.os ? [] : [[[8], S.big ? 'Sair do Big Picture' : 'Big Picture']]), ...(r || cloud() ? [[[16], `Segure para finalizar ${(r || cloud()).name}`]] : [])];
}
function drawHints() {
  const on = padOn(), bar = $('#hints');
  document.body.classList.toggle('pad', on);
  bar.hidden = !on;
  const html = on && S ? hints().map(([keys, text]) => `<span>${keys.map(key).join('')}${esc(text)}</span>`).join('') : '';
  if (bar.html !== html) bar.innerHTML = bar.html = html;
}

// ---- tela ----
const btn = (act, text, cls = 'btn', extra = '') => `<button data-act="${act}" class="${cls}" ${extra}>${text}</button>`;
const seg = (name, options, current, off) => `<div class="seg" role="radiogroup" aria-label="${esc(name)}">${options.map(o =>
  `<button role="radio" data-seg="${esc(name)}" data-v="${esc(o.v)}" aria-checked="${o.v === current}" ${off ? 'disabled' : ''}>${esc(o.label)}</button>`).join('')}</div>`;
const profiles = (g, off) => seg('perfil', S.profiles.map(x => ({ v: x.id, label: x.name })), profileOf(g).id, off);

function draw() {
  // redesenhar não pode tirar o foco de quem está no controle ou no teclado
  const f = document.activeElement, key = f?.dataset && JSON.stringify(f.dataset), focusVisible = f?.matches(':focus-visible');
  const g = game(), mine = playing() && S.job.game === g?.id;
  document.body.classList.toggle('playing', mine);
  document.body.classList.toggle('big', S.big);
  document.body.classList.toggle('os', !!S.os);
  drawArt(g, mine);
  drawNews();
  $('#page').innerHTML = !g ? empty() : (logo(g) ? `<h1><img src="${logo(g)}" alt="${esc(g.name)}" decoding="sync"></h1>` : `<h1>${esc(g.name)}</h1>`) + (mine ? preparing(g) : front(g));
  arrive(g, mine);
  if (!mine) {
    drawGames(g);
    $('#dock').innerHTML = !g ? '' : tags(g).map(([id, name, text, warn]) => `<button class="cell${warn ? ' warn' : ''}" data-sheet="${id}">${ic(id)}<small>${name}</small><b>${esc(text)}</b></button>`).join('');
  }
  if (sheet && !f?.matches('#sheet input')) drawSheet(); // não apaga o que está sendo digitado
  if ($('#cloud').open) drawCloud();
  drawHints();
  const now = document.activeElement;
  if (now === document.body || !shown(now)) ([...(modal() ?? document).querySelectorAll('button:enabled')].find(b => JSON.stringify(b.dataset) === key && shown(b)) ?? target())?.focus({ preventScroll: true, focusVisible });
}

let stores = []; // jogos da Steam e da Epic que ainda não estão na lista
const storeText = () => `${stores.length} ${stores.length > 1 ? 'jogos' : 'jogo'} da ${[...new Set(stores.map(s => s.from))].join(' e da ')}`;
const empty = () => `<h1>Adicione seus jogos</h1><p>${stores.length ? `Achei ${storeText()} neste PC. Também dá para escolher a pasta de um HD externo.` : 'Conecte o HD externo e escolha a pasta onde os jogos ficam. Cada subpasta vira um jogo.'}</p><div class="launch">${btn('add', stores.length ? 'Adicionar jogos' : 'Escolher pasta', 'play')}${btn('cloud', 'Jogos em nuvem')}</div>`;

const ic = id => `<svg class="ic" aria-hidden="true"><use href="#i-${id}"/></svg>`;
function front(g) {
  const busy = S.job.kind === 'copy', warns = Object.values(live[g.id] ?? {}).filter(s => s.state === 'warn').map(s => s.text);
  if (g.stuck) warns.unshift(`O disco ${S.os ? g.drive : g.root.slice(0, 2)} ainda não respondeu. Se ele estava em repouso, espere alguns segundos. Se continuar assim, desconecte o cabo, espere 10 segundos e ligue de novo.`);
  else if (!g.found) warns.unshift(`Não achei ${g.root}. Conecte o HD e o jogo é liberado sozinho. Se ele mudou de lugar, aponte a nova pasta em Este jogo.`);
  if (running() === g) return S.job.ending ? `<p class="now">Fechando o jogo. Pode levar até 30 segundos.</p><div class="launch">${btn('', 'Finalizando', 'play', 'disabled')}</div>`
    : `<p class="now">Jogo aberto</p><div class="launch">${btn('back', key(0) + ic('play') + 'Voltar ao jogo', 'play')}${btn('end', key(1) + 'Finalizar jogo', 'btn end')}</div>`;
  return `${warns.map(w => `<p class="say">${esc(w)}</p>`).join('')}
  ${crowd?.apps.length && g.found && !busy ? `<div class="crowd"><p>Só ${gb(crowd.free)} de memória livre. Fechar o que não for usar ajuda o jogo.</p><div class="row">${crowd.apps.map(a => btn('closeApp', `Fechar ${esc(a.name)}<small>${gb(a.bytes)}</small>`, 'btn', `data-app="${esc(a.id)}"`)).join('')}</div></div>` : ''}
  <div class="launch">${busy ? btn('', 'Copiando', 'play', 'disabled') : btn('play', key(0) + ic('play') + 'Jogar', 'play', g.found ? '' : 'disabled')}<p id="vet">${vetText()}</p>
    <div class="profile">${S.os ? '<div class="row">' : `<span>Perfil</span><div class="row">${profiles(g, busy)}<button data-sheet="perfis" class="btn quiet">Editar</button><button data-sheet="analise" class="btn">${ic('analise')}${g.cuts.length ? `Análise: ${g.cuts.length} ${g.cuts.length === 1 ? 'corte' : 'cortes'}` : 'Análise'}</button>`}<button data-act="favorite" class="btn quiet star" aria-pressed="${g.favorite}" aria-label="Favorito">${ic('star')}</button></div></div></div>${g.last ? recap(g) : ''}`;
}

const copying = g => S.job.kind === 'copy' && S.job.game === g.id;
const inSsd = g => g.ssd !== 'pronta' ? '' : g.ssdPart ? `${g.ssdPart} GB no SSD` : 'No SSD';
const copied = g => `Copiando ${Math.floor((live[g.id]?.files?.pct ?? 0) * 100)}%`;
function tags(g) {
  if (S.os) return osTags(g);
  const p = profileOf(g), on = S.settings.filter(s => s.group === 'Experimental' && value(p, s.key) === 'on' && S.gpu.gen >= s.minGen).map(s => s.label.replace(/ \(.*| mais nova/, ''));
  return [
    ['DLSS', 'DLSS', S.gpu.gen < 20 ? 'Indisponível' : label(p, 'dlss').replace(' desempenho', '')],
    ['Imagem', 'Imagem', tuning(g) && g.tune ? 'Nível ' + g.tune.name : !S.gpu.name || value(p, 'fps') === '0' ? 'Sem limite' : label(p, 'fps') + ' FPS'],
    ['Desempenho', 'Desempenho', value(p, 'ultra') === 'on' ? 'Modo ultra' : value(p, 'ram') === '0' ? 'Normal' : label(p, 'ram') + ' na RAM'],
    ['Overlay', 'Overlay', label(p, 'ov')],
    ['Experimental', 'Experimental', on.join(', ') || 'Nada ligado'],
    ['arquivos', 'Este jogo', copying(g) ? copied(g) : g.stuck ? 'Sem resposta' : !g.found ? 'Não achei' : inSsd(g) || g.drive, !g.found],
    ['shaders', 'Shaders', newDriver(g) ? 'Recompilar' : gb(S.cache.bytes), newDriver(g)],
    ['controle', 'Controle', padText(), padOn() && low()],
  ];
}

// etapas do preparo e até onde cada uma devolve a cor à arte
const STEPS = [['files', 'Arquivos', .05], ['quality', 'Qualidade', .08], ['driver', 'Placa de vídeo', .12], ['shaders', 'Shaders', .16], ['system', 'Sistema', .6], ['ram', 'Memória', .7], ['start', 'Jogo', 1]];
const steps = () => S.os ? STEPS.filter(([id]) => id === 'system' || id === 'start') : STEPS; // no sistema próprio, só o Proton e o jogo
function preparing(g) {
  const l = live[g.id] ?? {};
  return `<ol class="steps">${steps().map(([id, name]) => `<li ${l[id] ? `data-state="${l[id].state}"` : ''}><b>${name}</b><span data-live="${id}">${esc(l[id]?.text ?? '')}</span></li>`).join('')}</ol>
  <div class="launch">${btn('', l.start?.state === 'live' ? 'Jogando' : 'Preparando', 'play', 'disabled')}</div>`;
}
function painted(g) {
  let from = 0;
  for (const [id, , to] of steps()) {
    const l = live[g.id]?.[id];
    if (!l) break;
    if (l.state === 'run') return from + (to - from) * (l.pct ?? 0);
    from = to;
  }
  return from;
}
// Sem jogos na lista, capas conhecidas flutuam no fundo. Cada uma aparece quando termina de chegar.
const POSTERS = [292030, 1551360, 2358720, 208650, 1174180, 1245620, 1593500, 3240220, 1091500]; // das mais distantes às mais próximas
function drawFloat(on) {
  const f = $('#float');
  f.hidden = !on;
  if (!on || f.children.length) return;
  for (const app of POSTERS) {
    const i = f.appendChild(new Image());
    i.onload = () => i.className = 'in';
    call('poster', { app }).then(src => { if (src) i.src = src; });
  }
}
addEventListener('pointermove', e => {
  const f = $('#float');
  if (f.hidden) return;
  f.style.setProperty('--mx', (.5 - e.clientX / innerWidth).toFixed(3));
  f.style.setProperty('--my', (.5 - e.clientY / innerHeight).toFixed(3));
}, { passive: true });
function drawArt(g, mine) {
  drawFloat(!g);
  const h = g && (still === g.id ? hero(g) : art[g.id]?.hero), hot = $('#hot');
  $('#art').style.setProperty('--p', mine ? 34 + painted(g) * 78 : 115);
  if (mine && h) $('#cold').src = h;
  if (g && h == null) return; // ainda buscando: a arte anterior fica até a nova chegar
  $('#cold').hidden = !h;
  if ((h || null) === (hot.on ?? null)) return;
  // o jogo novo entra por um corte inclinado, vindo do lado das lâminas
  $('#last').hidden = !hot.on || !h;
  if (hot.on) $('#last').src = hot.on;
  hot.hidden = !h;
  if (h) hot.src = h;
  hot.on = h || null;
  if (h && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
    const cut = x => `polygon(calc(${x}vw + 7.92vh) 0, 130% 0, 130% 100%, calc(${x}vw - 7.92vh) 100%)`;
    hot.animate([{ clipPath: cut(100) }, { clipPath: cut(-10) }], { duration: 480, easing: 'cubic-bezier(.2,.8,.2,1)' });
  }
}

// Só as lâminas na tela ou perto dela buscam arte. As outras soltam a imagem, então uma lista enorme pesa como uma pequena.
const near = new Set(), blades = new Map();
const watch = new IntersectionObserver(seen => {
  for (const e of seen) near[e.isIntersecting ? 'add' : 'delete'](e.target.dataset.game);
  draw();
}, { root: $('#games'), rootMargin: '0px 50%' });

// As lâminas não são recriadas a cada redesenho: é isso que deixa a passagem entre jogos animada.
function drawGames(g) {
  const track = $('#track');
  $('#games').hidden = !g;
  $('#count').textContent = S.games.length > 1 ? `${S.games.indexOf(g) + 1} de ${S.games.length}` : '';
  const row = S.games.map(x => {
    let b = blades.get(x.id);
    if (!b) { b = document.createElement('button'); b.className = 'blade'; b.dataset.game = x.id; blades.set(x.id, b); watch.observe(b); }
    const on = near.has(x.id) || x === g, c = on && cover(x), l = on && logo(x), i = c === false && on && icon(x), mark = running() === x ? 'Jogo aberto' : x.stuck ? 'HD sem resposta' : !x.found ? 'HD desconectado' : inSsd(x);
    const html = (c ? `<img class="pic" src="${c}" alt="">` : '') + (x.favorite ? ic('star') : '') + `<span class="foot">${i ? `<img class="app" src="${i}" alt="">` : ''}${l ? `<img src="${l}" alt="">` : esc(x.name)}${mark ? `<span class="mark${x.found ? ' good' : ''}">${mark}</span>` : ''}</span>`;
    if (b.html !== html) b.innerHTML = b.html = html;
    b.classList.toggle('off', !x.found);
    b.classList.toggle('wait', c === null);
    b.ariaCurrent = x === g;
    b.ariaLabel = [x === g ? `Jogar ${x.name}` : x.name, mark].filter(Boolean).join(', ');
    return b;
  });
  const extra = (act, html, good) => {
    let b = track.querySelector(`[data-act=${act}]`);
    if (!b) { b = document.createElement('button'); b.className = 'blade ' + act; b.dataset.act = act; }
    html = `<span class="foot">${html}${good ? `<span class="mark good">${good}</span>` : ''}</span>`;
    if (b.html !== html) b.innerHTML = b.html = html;
    return b;
  };
  row.push(extra('cloud', ic('nuvem') + 'Jogos em nuvem', cloud() && 'Aberto'), extra('add', '<i></i>Adicionar jogos', stores.length && `Achei ${storeText()}`));
  for (const [id, b] of blades) if (!row.includes(b)) { watch.unobserve(b); blades.delete(id); near.delete(id); }
  if (row.length !== track.children.length || row.some((b, i) => b !== track.children[i])) track.replaceChildren(...row);
  track.style.setProperty('--i', S.games.indexOf(g));
  track.style.setProperty('--rest', S.games.length + 1 - S.games.indexOf(g));
}

// ---- jogos em nuvem ----
const cloud = () => S.clouds.find(c => c.id === S.cloud); // aberto, na tela ou atrás do launcher
function drawCloud() {
  $('#cloud').innerHTML = `<div class="head"><h2 id="cloudTitle">Jogos em nuvem</h2>${btn('leave', key(1) + 'Voltar', 'btn quiet')}</div>
  ${S.clouds.map(c => `<button class="service" data-act="stream" data-cloud="${c.id}">${key(16)}<b>${esc(c.name)}</b><span>${esc(c.about)}</span><em>${ic('play')}${S.cloud === c.id ? 'Voltar ao jogo' : 'Abrir em tela cheia'}</em></button>`).join('')}
  ${cloud() ? btn('cloudOff', `Fechar o ${esc(cloud().name)}`, 'btn end') : ''}
  <p class="dim">Na primeira vez, use o teclado e o mouse, ou o celular em Ajustes > Controle, para entrar com a sua conta da Microsoft. O login fica guardado só neste PC. Os jogos disponíveis dependem da sua conta.</p>
  <p class="dim">${S.pad.hold || S.os ? 'Lá dentro, um toque no botão Xbox traz esta tela, e outro volta. Segurar fecha.' : 'Lá dentro, F11 volta ao launcher e Alt + F4 fecha. O botão Xbox está desligado em Ajustes > Controle.'}</p>`;
}

// ---- modais ----
const part = (...html) => `<div class="part">${html.join('')}</div>`;

// o launcher está cuidando da qualidade deste jogo?
const tuning = g => g.tunable && value(profileOf(g), 'tune') !== '0';
const tuneNote = g => !g.tunable ? `<p class="locked">O nível automático só existe em God of War, Batman: Arkham Knight e Cyberpunk 2077. Para ${esc(g.name)}, escolha o que tirar na análise.</p><button data-sheet="analise" class="btn">Abrir a análise</button>`
  : !tuning(g) ? '' : `<p class="level">${g.tune?.goal === +value(profileOf(g), 'tune') ? esc(g.tune.note || `Nível ${g.tune.name}. Jogue pelo menos 2 minutos e o launcher mede se está certo.`) : 'O nível é escolhido quando você apertar Jogar.'}</p>${g.tuned ? btn('untune', 'Voltar aos ajustes originais', 'btn quiet') : ''}`;
let programs; // os abertos agora e os já escolhidos para fechar ao jogar
const shutList = () => part(`<div class="name">Fechar ao jogar</div><p class="dim">Os marcados fecham quando um jogo abre e voltam quando ele fecha, menos no perfil Sem otimização. Se algo não estiver salvo, o programa pergunta e fica aberto. O navegador só volta com as abas se estiver configurado para isso. Programas que estão só ao lado do relógio não aparecem aqui.</p>`,
  !programs ? '<p>Vendo o que está aberto</p>' : programs.length ? `<div class="cuts">${programs.map(p => `<button class="cut" data-shut="${esc(p.id)}" aria-pressed="${p.on}"><b>${esc(p.name)}</b><span>${p.bytes ? gb(p.bytes) + ' de memória' : 'Fechado agora'}</span></button>`).join('')}</div>` : '<p>Nenhum programa com janela está aberto agora.</p>');
function toggleShut(id) { const p = programs.find(p => p.id === id); p.on = !p.on; draw(); return call('shut', { app: id, name: p.name }); }
function settingsSheet(group, g) {
  const p = profileOf(g);
  return `<p class="dim">${S.os ? 'Vale para todos os jogos' : `Perfil ${esc(p.name)}. Vale para todos os jogos que usam este perfil`}, na próxima vez que você apertar Jogar.</p>
  ${S.settings.filter(s => s.group === group).map(s => {
    const alien = s.driver && !S.gpu.name, off = alien || S.gpu.gen < s.minGen;
    return `<div class="set"><div class="name">${esc(s.label)}</div><p class="dim">${esc(s.help)}</p>${seg(s.key, s.options, off ? s.options[0].v : value(p, s.key), off)}
      ${alien ? '<p class="locked">Só funciona com placa NVIDIA.</p>' : off ? `<p class="locked">Exige RTX ${s.minGen} ou mais nova. A sua é ${esc(S.gpu.name.replace('NVIDIA GeForce ', ''))}.</p>` : ''}${s.key === 'tune' ? tuneNote(g) : ''}</div>`;
  }).join('')}${group === 'Overlay' && !S.os ? part('<p class="dim">Mostra FPS, 1% mais lento, gráfico de quadros, placa, processador, memória e ventoinhas. FPS e temperatura do processador precisam da permissão de administrador.</p>', btn('overlay', 'Ver exemplo na tela')) : ''}${group === 'Desempenho' && !S.os ? shutList() : ''}`;
}
// Xbox One S branco, visto de frente
const PADSVG = (() => {
  const face = (i, x, y) => `<g data-b="${i}" class="face"><circle cx="${x}" cy="${y}" r="14.5"/><text x="${x}" y="${y + 6.5}">${BUTTONS[i]}</text></g>`;
  const stick = (c, i, x, y) => `<circle class="well" cx="${x}" cy="${y}" r="30"/><g class="${c}"><g data-b="${i}" class="stick"><circle cx="${x}" cy="${y}" r="23"/><circle class="grip" cx="${x}" cy="${y}" r="15.5"/></g></g>`;
  const arm = (i, d) => `<path data-b="${i}" class="arm" d="${d}"/>`;
  return `<svg id="pad" viewBox="30 0 400 288" role="img" aria-label="Controle do Xbox One S">
  <defs><linearGradient id="shell" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fbfcff"/><stop offset=".55" stop-color="#dfe5ef"/><stop offset="1" stop-color="#aab6ca"/></linearGradient></defs>
  <g class="trigger"><path d="M101 46c0-26 11-42 30-42 16 0 26 12 29 38z"/><path class="t6" fill-opacity="0" d="M101 46c0-26 11-42 30-42 16 0 26 12 29 38z"/><path d="M359 46c0-26-11-42-30-42-16 0-26 12-29 38z"/><path class="t7" fill-opacity="0" d="M359 46c0-26-11-42-30-42-16 0-26 12-29 38z"/><text x="131" y="29">LT</text><text x="329" y="29">RT</text></g>
  <g data-b="4" class="bumper"><path d="M80 86c4-32 22-46 52-48l54 5 14 30z"/><text x="138" y="54">LB</text></g><g data-b="5" class="bumper"><path d="M380 86c-4-32-22-46-52-48l-54 5-14 30z"/><text x="322" y="54">RB</text></g>
  <path fill="url(#shell)" d="M132 58c-29 0-47 13-57 41-16 50-30 108-30 147 0 38 29 47 49 25 20-24 34-50 63-54 24-3 122-3 146 0 29 4 43 30 63 54 20 22 49 13 49-25 0-39-14-97-30-147-10-28-28-41-57-41-16 0-22 7-36 7H168c-14 0-20-7-36-7z"/>
  <path class="seam" d="M168 65c10 26 28 40 62 40s52-14 62-40M80 118c22 66 58 88 72 98M380 118c-22 66-58 88-72 98"/>
  ${stick('ls', 10, 130, 118)}${stick('rs', 11, 284, 172)}
  <circle class="well" cx="176" cy="172" r="30"/><path class="cross" d="M168 148h16v16h16v16h-16v16h-16v-16h-16v-16h16z"/>${arm(12, 'M168 148h16v16h-16z')}${arm(13, 'M168 180h16v16h-16z')}${arm(14, 'M152 164h16v16h-16z')}${arm(15, 'M184 164h16v16h-16z')}
  ${face(3, 330, 87)}${face(1, 361, 118)}${face(0, 330, 149)}${face(2, 299, 118)}
  <g data-b="16" class="guide"><circle cx="230" cy="84" r="17"/><path d="M222 77c4 2 11 9 15 16M238 77c-4 2-11 9-15 16"/></g>
  <g data-b="8" class="small"><circle cx="203" cy="122" r="9"/><path d="M199 118.5h5v4.5h-5zM202 123v2.5h5V121h-3"/></g><g data-b="9" class="small"><circle cx="257" cy="122" r="9"/><path d="M253 119h8M253 122h8M253 125h8"/></g></svg>`;
})();
let faults = null, measuring = false;
const faultText = () => !faults ? '' : !faults.count ? 'O Windows não anotou nenhuma falha de disco nos últimos 30 dias.'
  : `O Windows anotou ${faults.count === 1 ? 'uma falha' : `${faults.count} falhas`} de disco nos últimos 30 dias, a última ${when(faults.last)}. Ele não diz qual foi o disco.`;
// O launcher deixa 10 GB livres no SSD.
const ssdPart = (g, busy) => {
  const room = S.ssdFree - 10 * 2 ** 30, off = busy || !g.found ? 'disabled' : '', parts = [4, 8, 16, 32].filter(n => n * 2 ** 30 < Math.min(g.size, room));
  const say = g.ssd === 'pronta' ? g.ssdPart ? `${g.ssdPart} GB deste jogo estão no SSD, e o resto é lido do HD. Deixe o HD ligado para jogar.` : 'O jogo abre da cópia no SSD.'
    : g.ssd ? 'A cópia no SSD está incompleta, então o jogo ainda abre do HD.'
    : g.size < room ? 'Copiado para o SSD, o jogo carrega bem mais rápido.' : `O jogo inteiro não cabe no SSD${parts.length ? ', mas dá para copiar uma parte' : ''}.`;
  return `<div class="name">SSD</div><p>${say} Livre no SSD: ${gb(S.ssdFree)}.</p>`
    + (g.ssd ? `<div class="row">${g.ssd === 'pronta' ? '' : btn('toSsd', 'Continuar cópia', 'btn', off)}${btn('dropSsd', 'Apagar do SSD', 'btn', busy ? 'disabled' : '')}</div>`
      : `<div class="row">${g.size < room ? btn('toSsd', `Copiar tudo, ${gb(g.size)}`, 'btn', off) : ''}${parts.map(n => btn('toSsd', `Copiar ${n} GB`, 'btn', `data-part="${n}" ${off}`)).join('')}</div>
        ${parts.length ? '<p class="dim">Na cópia de uma parte vão os arquivos que o jogo mais usa. O Windows pede permissão uma vez, para ligar essa parte ao resto no HD.</p>' : ''}`);
};
const SHEETS = {
  perfis: g => ['Perfis', part(`<p class="dim">O perfil escolhido vale para ${esc(g.name)}. Cada ficha da tela inicial mostra e altera os ajustes dele.</p>`, profiles(g))
    + part(`<div class="row"><input type="text" id="profileName" aria-label="Nome do perfil" value="${esc(profileOf(g).name)}" maxlength="40">${btn('newProfile', 'Criar a partir deste')}${S.profiles.length > 1 ? btn('deleteProfile', 'Apagar perfil', 'btn quiet') : ''}</div>`)
    + (S.battery.has ? part('<div class="name">Fora da tomada</div><p class="dim">Com o notebook na bateria, todos os jogos abrem com este perfil. O perfil escolhido em cada jogo não muda.</p>', seg('bateria', [{ v: '', label: 'Não trocar' }, ...S.profiles.map(x => ({ v: x.id, label: x.name }))], S.battery.profile)) : '')],
  partidas: matchSheet,
  analise: analysisSheet,
  arquivos: g => {
    const busy = S.job.kind !== '';
    return ['Este jogo', part(`<p>${g.stuck ? `O disco ${g.root.slice(0, 2)} ainda não respondeu.` : !g.found ? `Não achei o jogo em ${esc(g.root)}. Conecte o HD ou aponte a nova pasta.` : `${esc(g.root)}, ${gb(g.size)}`}</p>`, btn('relocate', g.found ? 'Trocar pasta' : 'Apontar pasta', 'btn', busy ? 'disabled' : ''))
      + (g.store || g.system && !g.ssd ? '' : part(copying(g)
        ? `<p data-live="files">${esc(live[g.id]?.files?.text ?? 'Listando os arquivos')}</p><progress max="1" value="${live[g.id]?.files?.pct ?? 0}"></progress>${btn('cancel', 'Parar cópia')}`
        : ssdPart(g, busy)))
      + part('<div class="name">Disco</div>', `<p>${g.speed ? `Leitura de ${num(g.speed.now)} MB/s, medida ${when(g.speed.at)}. ${esc(g.speed.verdict)}` : 'A velocidade de leitura deste disco ainda não foi medida.'}</p><p class="dim">${faultText()}</p>`,
        btn('speed', measuring ? 'Medindo' : 'Medir velocidade', 'btn', busy || !g.found ? 'disabled' : ''))
      + savesPart(g, busy)
      + part('<p class="dim">A capa é procurada na Steam por este nome. Se vier errada, corrija o nome.</p>', `<input type="text" id="name" aria-label="Nome do jogo" value="${esc(g.name)}" maxlength="80">`)
      + part(`<p>Abre ${esc(g.exe)}${g.store ? `, pela ${g.store.startsWith('steam') ? 'Steam' : 'Epic'}` : ''}</p>`, g.direct ? `<p class="dim">Esse é o programa da Paradox. Dá para abrir o jogo direto, sem passar por ele.${S.gpu.name ? ' Assim o DLSS e o limite de FPS do driver também passam a valer.' : ''}</p>` : '', `<div class="row">${g.direct ? btn('direct', 'Abrir o jogo direto', 'btn', busy ? 'disabled' : '') : ''}${btn('exe', 'Trocar executável', 'btn', busy ? 'disabled' : '')}${btn('remove', 'Tirar da lista', 'btn quiet', busy ? 'disabled' : '')}</div>`)
      + (g.store ? '' : part('<div class="name">Opções de abertura</div><p class="dim">Texto que o jogo recebe ao abrir, para quem já sabe o que quer. Cada jogo aceita as suas: em muitos feitos na Unreal, -dx11 troca para o DirectX 11.</p>', `<input type="text" id="args" aria-label="Opções de abertura" value="${esc(g.args)}" maxlength="300" spellcheck="false" placeholder="Nenhuma">`))];
  },
  shaders: g => ['Shaders', part(`<p>${newDriver(g) ? 'O driver de vídeo mudou desde a última vez, então o jogo vai recompilar os shaders ao abrir. ' : ''}O driver guarda ${gb(S.cache.bytes)} de shaders prontos, ${S.cache.unlimited ? 'sem limite de tamanho.' : 'e apaga os antigos quando enche.'}</p>`,
    '<p class="dim">Quem compila é o jogo ou o driver. Sem limite, nada precisa ser compilado de novo por falta de espaço.</p>',
    '<p class="dim">Em jogos Unreal 4 e 5, dá para pedir que eles criem os shaders no carregamento, e não no meio da partida: Ajustes > Desempenho > Preparar shaders.</p>',
    S.gpu.name ? `<div class="row">${btn('cache', S.cache.unlimited ? 'Voltar ao limite' : 'Tirar o limite')}${S.nvidiaApp ? btn('nvidia', 'Abrir NVIDIA App', 'btn quiet') : ''}</div>` : '')],
  controle: () => {
    const p = padOn(), combo = (keys, text) => `<li><span>${keys.map(key).join('')}</span>${text}</li>`;
    return ['Controle', part(PADSVG, `<div class="row"><p>${p ? `${padText()}. Aperte os botões: o desenho acompanha.` : 'Nenhum controle respondendo. Ligue um por cabo USB ou por Bluetooth e aperte qualquer botão.'} <b id="lastKey" aria-live="polite"></b></p>${p ? btn('rumble', 'Testar vibração') : ''}</div>`,
        p && !S.pad.on ? '<p class="dim">Este controle funciona no launcher, mas não está no modo Xbox. O botão Xbox e muitos jogos não vão responder a ele. Vários genéricos têm um modo X-input: o manual diz quais botões segurar ao ligar.</p>' : '')
      + part('<div class="name">Conectar por Bluetooth</div><p class="dim">Vale para o Xbox e para genéricos. Ligue o controle e segure o botão de parear até a luz piscar rápido. No Xbox One S, ele fica em cima, perto da entrada do cabo; nos outros, veja o manual. Um controle que já foi conectado aqui volta sozinho ao ligar.</p>',
        nearby?.list.length ? `<div class="list near">${nearby.list.map(d => `<button data-file data-act="join" data-device="${esc(d.id)}"><span>${esc(d.name)}</span><span>${nearby.join === d.id ? 'Conectando…' : 'Conectar'}</span></button>`).join('')}</div>` : '',
        nearby && !nearby.on && !nearby.list.length ? '<p>Nenhum controle em modo de parear por perto. Veja se a luz está piscando rápido e procure de novo.</p>' : '',
        nearby?.on ? `<div class="row"><p role="status">Procurando controles…</p>${btn('nearOff', 'Parar', 'btn quiet')}</div>` : nearby?.join ? '' : btn('near', nearby ? 'Procurar de novo' : 'Procurar controles'))
      + phonePart()
      + part('<div class="name">Botão Xbox</div><p class="dim">Um toque vai do jogo para o launcher, e outro volta ao jogo. Segurar fecha o jogo aberto e traz o launcher: o controle vibra na hora de soltar. Sem fio, ele se desliga se você continuar segurando.</p>',
        seg('segurar', [{ v: '3000', label: 'Segurar 3 s' }, { v: '5000', label: 'Segurar 5 s' }, { v: '0', label: 'Desligado' }], String(S.pad.hold)))
      + part('<div class="name">Atalhos com o jogo aberto</div>', `<ul class="combos">${combo([16], 'Ir ao launcher ou voltar ao jogo, com um toque')}${combo([16, 3], 'Mostrar ou esconder as estatísticas')}${combo([16, 12, 13], 'Aumentar ou baixar o volume')}${combo([16, 2], 'Tirar ou devolver o som')}</ul>
        <p class="dim">No Windows, o botão Xbox também abre a Game Bar. Se ela atrapalhar, desligue o botão nos ajustes dela.</p>${btn('gamebar', 'Ajustes da Game Bar', 'btn quiet')}`)
      + part('<div class="name">Big Picture</div><p class="dim">Tela cheia ampliada, para usar de longe. Entra e sai pelo botão Exibir do controle ou F11. Segurar o botão Xbox sempre abre assim.</p>',
        seg('big', [{ v: 'off', label: 'Só quando eu pedir' }, { v: 'on', label: 'Sempre ao abrir' }], S.bigStart ? 'on' : 'off'), btn('quit', 'Fechar o launcher', 'btn quiet'))
      + part('<div class="name">Com o launcher fechado</div><p class="dim">Um processo leve inicia com o Windows e abre o launcher quando você segura o botão Xbox.</p>',
        seg('fechado', [{ v: 'on', label: 'Abrir pelo controle' }, { v: 'off', label: 'Não abrir' }], S.pad.always ? 'on' : 'off'))
      + part(`<p>${S.xbox ? `O driver oficial da Microsoft está instalado, versão ${esc(S.xbox)}.` : 'O driver oficial da Microsoft não está instalado. Conecte o controle por cabo e procure nas atualizações opcionais do Windows.'}</p>`,
        `<div class="row">${btn('update', 'Procurar no Windows Update')}${btn('xbox', 'Abrir Acessórios do Xbox', 'btn quiet')}</div>`)];
  },
};
// ---- movimento ----
// A tela é redesenhada a qualquer aviso. Guardar quando cada parte entrou deixa a animação seguir de onde estava, sem recomeçar nem ser cortada.
const calm = matchMedia('(prefers-reduced-motion: reduce)'), entered = {};
let shownTab = 0, shownGame = -1;
function enter(name, key, el, frames, ms, delay = 0) {
  if (entered[name]?.key !== key) entered[name] = { key, at: performance.now() };
  const t = performance.now() - entered[name].at;
  if (el && t < ms + delay && !calm.matches) el.animate(frames, { duration: ms, delay, easing: 'cubic-bezier(.2,.8,.2,1)', fill: 'backwards' }).currentTime = t;
}
// o nome e os botões chegam do lado para onde se passou; ao abrir um jogo, uma faixa quente cruza a tela
function arrive(g, mine) {
  const at = S.games.indexOf(g), key = `${g?.id} ${mine} ${running() === g}`;
  if (entered.page0?.key !== key) { arrive.from = at < shownGame ? -46 : 46; shownGame = at; }
  [...$('#page').children].forEach((el, i) => enter('page' + i, key, el, [{ opacity: 0, translate: arrive.from + 'px 0' }, {}], 420, i * 60));
  enter('sweep', mine, mine ? $('#sweep') : null, [{ transform: 'translateX(-60vw) skewX(-9deg)', opacity: 1 }, { transform: 'translateX(130vw) skewX(-9deg)', opacity: 1 }], 720);
}

// partes que os dois sistemas mostram
const phoneLink = f => `<svg class="link ${f.on ? 'on' : f.code ? 'wait' : ''}" viewBox="0 0 360 84" aria-hidden="true"><path class="air" d="M92 42H252"/><g class="dots"><circle cx="112" cy="42" r="4"/><circle cx="152" cy="42" r="4"/><circle cx="192" cy="42" r="4"/><circle cx="232" cy="42" r="4"/></g><path d="M34 8h30l-6 68H28zM43 68h8"/><path d="M270 12h76l-6 44h-76zM296 56l-2 16M314 56l-2 16M282 74h42"/></svg>`;
const phonePart = () => { const f = S.phone; return part('<div class="name">Usar o celular</div><p class="dim">Ligue o controle no celular, por Bluetooth ou cabo, e abra lá o aplicativo MT Launcher: os comandos chegam a este PC pela rede, então ele nem precisa ter Bluetooth. O celular também serve de mouse e teclado, bom para digitar senhas. Os dois precisam estar na mesma rede. O aplicativo está em github.com/matheusps98/mt-launcher, na versão mais nova.</p>', phoneLink(f),
        f.driver ? '' : `<p class="locked">${S.os ? 'O sistema não deixou criar o controle virtual. Reinicie o PC e tente de novo.' : 'Falta o driver do controle virtual. Ele vem no instalador do MT Launcher: instale de novo com essa opção marcada.'}</p>`,
        f.on ? `<p role="status">${esc(f.on)} está conectado.</p>` : '', f.note ? `<p role="status">${esc(f.note)}</p>` : '',
        f.code ? `<p class="code" role="img" aria-label="Código ${[...f.code].join(' ')}">${[...f.code.slice(0, 4), '-', ...f.code.slice(4)].map(l => `<span>${l}</span>`).join('')}</p><div class="row"><p class="dim">Digite este código no celular. Ele vale por 3 minutos.</p>${btn('phoneStop', 'Cancelar', 'btn quiet')}</div>` : btn('phonePair', 'Mostrar o código'),
        f.known.length ? `<ul class="phones">${f.known.map(x => `<li><span>${esc(x.name)}</span>${btn('phoneForget', 'Esquecer', 'btn quiet', `data-phone="${esc(x.id)}"`)}</li>`).join('')}</ul>` : ''); };
const savesPart = (g, busy) => part('<div class="name">Saves</div>', `<p class="dim">Ao fechar o jogo, uma cópia dos saves fica guardada neste PC. Ficam as 5 últimas.</p>`,
        g.saves.length ? `<ul class="copies">${g.saves.map(c => `<li><span>${when(c.at)}</span><span class="dim">${size(c.size)}</span>${btn('restoreSaves', 'Voltar a esta', 'btn quiet', `data-copy="${esc(c.name)}" ${busy || !g.found ? 'disabled' : ''}`)}</li>`).join('')}</ul>` : '<p>Nenhuma cópia ainda.</p>',
        `<div class="row">${btn('keepSaves', 'Copiar agora', 'btn', busy || !g.found ? 'disabled' : '')}${g.saves.length && !S.os ? btn('saves', 'Abrir pasta das cópias', 'btn quiet') : ''}</div>`,
        `<p class="dim">${S.savesTo ? `A segunda cópia, de todos os jogos, fica em ${esc(S.savesTo)}.` : `Se este PC estragar, essas cópias se perdem junto. Dá para guardar uma segunda em outra pasta, ${S.os ? 'como uma no HD dos jogos' : 'como a do Google Drive'}.`}</p>
        <div class="row">${btn('savesTo', S.savesTo ? 'Trocar a segunda pasta' : 'Guardar em outra pasta também', 'btn', busy ? 'disabled' : '')}${S.savesTo ? btn('savesToOff', 'Parar a segunda cópia', 'btn quiet') : ''}</div>`);

function drawSheet() {
  const d = $('#sheet'), top = d.querySelector('.body')?.scrollTop, [title, body] = (S.os && OSSHEETS[sheet] || SHEETS[sheet])?.(game()) ?? [sheet, settingsSheet(sheet, game())];
  d.innerHTML = `<nav class="tabs" aria-label="Ajustes"><div class="bumpers">${key(4)}${key(5)}</div>${tabs().map(([id, name]) => `<button data-sheet="${id}" aria-current="${id === sheet}">${ic(id)}${name}</button>`).join('')}</nav>
  <div class="body"><div class="head"><h2 id="sheetTitle">${title}</h2>${btn('close', key(1) + 'Fechar', 'btn quiet')}</div>${body}</div>`;
  d.querySelector('.body').scrollTop = top ?? 0;
  if (S.os && sheet === 'energia') drawHealth();
  const now = tabs().findIndex(([id]) => id === sheet), from = now < shownTab ? -26 : 26;
  if (entered.sheet?.key !== sheet) shownTab = now;
  const side = entered.sheet?.key === sheet ? entered.sheet.from : from;
  enter('sheet', sheet, d.querySelector('.tabs [aria-current=true]'), [{ translate: '-10px 0' }, {}], 260);
  entered.sheet.from = side;
  d.querySelectorAll('.body > .part').forEach((el, i) => enter('part' + i, sheet, el, [{ opacity: 0, translate: side + 'px 0' }, {}], 280, Math.min(i, 5) * 40));
  d.querySelectorAll('.code span').forEach((el, i) => enter('code' + i, S.phone.code, el, [{ opacity: 0, transform: 'translateY(70%) skewX(-24deg)' }, {}], 320, i * 55));
}
const tabs = () => S.os ? osTags(game()) : !game() ? [['controle', 'Controle']] : [['perfis', 'Perfis'], ['partidas', 'Partidas'], ['analise', 'Análise'], ...tags(game())];
let lastSheet = 'Desempenho'; // o botão X volta para a última ficha aberta
let byCell; // aberto por uma ficha da tela, e não pelo botão X
function openSheet(name) {
  if (S.os && !osTags(game()).some(([id]) => id === name)) name = 'rede';
  else if (!S.os && !game()) name = 'controle'; // o resto vale por jogo, e ainda não há nenhum
  if (!$('#sheet').open) byCell = !!document.activeElement.closest('[data-sheet]');
  sheet = lastSheet = name;
  if (name === 'analise') analyze(game());
  if (name === 'Desempenho') call('programs').then(p => { programs = p; draw(); });
  if (name === 'rede') { joining = ''; lookNets(); }
  if (S.os && name === 'energia') lookHealth();
  if (name === 'arquivos' && !S.os) call('faults').then(f => { faults = f; draw(); });
  drawSheet();
  if (!$('#sheet').open) $('#sheet').showModal();
  $('#sheet .body').scrollTop = 0;
  target()?.focus({ preventScroll: true });
}
$('#sheet').onclose = () => {
  const from = sheet;
  sheet = '';
  for (const k in entered) if (/^(sheet|part|code)/.test(k)) delete entered[k]; // ao abrir de novo, entra de novo
  const cell = byCell && $(`:is(#page, #dock) [data-sheet="${from}"]`); // procura de novo: pode ter sido redesenhada
  (cell && shown(cell) ? cell : target())?.focus({ preventScroll: true });
  drawHints(); // o foco pode ter voltado antes de a ficha fechar
};

function onStep({ game: id, step, state, text, pct }) {
  const before = live[id]?.[step];
  if (step === 'start' && state === 'live') S.job.live = true;
  (live[id] ??= {})[step] = { state, text, pct };
  if (before?.state !== state || pct == null) return draw();
  // durante o progresso só troca texto, barra e cor da arte; redesenhar tudo a cada aviso perderia cliques
  const g = game();
  if (id !== g?.id) return;
  document.querySelectorAll(`[data-live="${step}"]`).forEach(e => e.textContent = text);
  if ($('#sheet progress[max]')) $('#sheet progress[max]').value = pct;
  if (playing()) drawArt(g, true);
  else if ($('#dock [data-sheet=arquivos] b')) $('#dock [data-sheet=arquivos] b').textContent = copied(g);
}

// ---- ações ----
function arrived(fresh, show) {
  if (!fresh.length) return;
  if (show) select(fresh[0].id);
  if (show && fresh.length === 1 && !S.os) openSheet('analise');
  else toast(`${list(fresh.map(g => g.name))} ${fresh.length > 1 ? 'entraram' : 'entrou'} na lista.${S.os ? '' : ' A análise aparece antes da primeira partida.'}`, true);
}
const actions = {
  settings: () => S && openSheet(lastSheet), // um clique pode vir antes de a lista chegar
  scan: () => scan(true),
  add: async () => {
    const old = new Set(S.games.map(g => g.id));
    stores = await call('stores');
    const names = stores.map(s => s.name), more = names.length - 5;
    const mine = stores.length > 0 && await ask(`Achei ${storeText()} neste PC: ${more > 1 ? `${names.slice(0, 5).join(', ')} e mais ${more}` : names.join(', ')}.`, names.length > 1 ? 'Adicionar todos' : 'Adicionar', 'Escolher uma pasta');
    if (mine === undefined) return;
    await (mine ? act('addStores', {}) : withFolder('add', {}, 'Escolha a pasta onde ficam seus jogos'));
    if (mine) { stores = await call('stores'); draw(); }
    arrived(S.games.filter(g => !old.has(g.id)), true);
  },
  play: async () => {
    const r = running(), next = game();
    if (next.fresh && sheet !== 'analise') return openSheet('analise'); // jogo novo: primeiro a análise, e de lá se joga
    if (r) {
      if (!await ask(`Finalizar ${r.name} e abrir ${next.name}? O que não foi salvo em ${r.name} se perde.`, 'Finalizar e abrir')) return;
      swapping = true;
      const closed = await endGame();
      swapping = false;
      if (!closed) return;
    }
    if (cloud() && !await ask(`Fechar o ${cloud().name} e abrir ${next.name}?`, 'Fechar e abrir')) return;
    session = work('play');
  },
  cloud: () => { drawCloud(); $('#cloud').showModal(); target().focus({ preventScroll: true }); drawHints(); },
  leave: () => $('#cloud').close(),
  stream: async d => {
    const r = running(), c = S.clouds.find(c => c.id === d.cloud);
    if (r && (!await ask(`Finalizar ${r.name} e abrir o ${c.name}? O que não foi salvo em ${r.name} se perde.`, 'Finalizar e abrir') || !await endGame())) return;
    act('cloud', { cloud: c.id });
  },
  cloudOff: () => act('cloudOff', {}),
  back: () => S.job.ending || call('back'),
  end: async () => { const r = running(); if (r && !S.job.ending && await ask(`Finalizar ${r.name}? O que não foi salvo no jogo se perde.`, 'Finalizar jogo')) endGame(); },
  toSsd: d => work('toSsd', d.part ? `Cópia pronta. ${d.part} GB do jogo agora são lidos do SSD.` : 'Cópia pronta. O jogo agora abre do SSD.', d.part ? { part: d.part } : {}),
  dropSsd: async () => await ask('Os saves e arquivos novos voltam para o HD e depois a cópia no SSD é apagada.', 'Apagar do SSD') && work('dropSsd', 'Cópia apagada do SSD.'),
  cancel: () => call('cancel'),
  close: () => $('#sheet').close(),
  cap: d => { const p = profileOf(game()); p.values.fps = d.cap; act('saveProfile', { profile: p }, `Limite de ${d.cap} FPS ligado. Vale na próxima partida.`); },
  untune: async () => {
    const p = profileOf(game());
    p.values.tune = '0';
    await setCuts(game(), []);
    await act('saveProfile', { profile: p });
    toast(game().tuned ? 'Os ajustes originais voltam na próxima vez que o jogo abrir com o HD conectado.' : 'Ajustes originais do jogo de volta.', !game().tuned);
  },
  overlay: () => act('overlay', { game: game().id }),
  big: () => call('window', { what: 'big' }),
  min: () => call('window', { what: 'min' }), max: () => call('window', { what: 'max' }), quit: () => call('window', { what: 'quit' }),
  relocate: () => withFolder('relocate', { game: game().id }, 'Escolha a pasta deste jogo', game().found ? game().root : ''),
  exe: () => { const g = game(); delete art[g.id]?.icon; withFolder('exe', { game: g.id }, 'Escolha o executável do jogo', g.found ? `${g.root}${S.os ? '/' : '\\'}${g.exe}`.replace(/[\\/][^\\/]*$/, '') : '', true); },
  speed: async () => { if (measuring) return; measuring = true; draw(); try { await act('speed', { game: game().id }); } finally { measuring = false; draw(); } },
  favorite: () => act('favorite', { game: game().id }),
  direct: () => { delete art[game().id]?.icon; act('direct', { game: game().id }, 'Agora o jogo abre direto.'); },
  remove: async () => { if (await ask(`Tirar ${game().name} da lista? Os arquivos do jogo ficam no HD, e ele só volta por Adicionar jogos.`, 'Tirar da lista')) { $('#sheet').close(); act('remove', { game: game().id }); } },
  cache: () => act('cache', { on: !S.cache.unlimited }, S.cache.unlimited ? 'Limite padrão do driver de volta.' : 'O driver não apaga mais shaders antigos.'),
  closeApp: async d => {
    $(`[data-app="${CSS.escape(d.app)}"]`).disabled = true;
    await call('closeApp', { app: d.app });
    await count();
    draw(); // se o programa ficou aberto, o botão volta
  },
  keepSaves: () => act('keepSaves', { game: game().id }, 'Saves copiados.'),
  restoreSaves: async d => {
    const g = game(), c = g.saves.find(x => x.name === d.copy);
    if (await ask(`Voltar os saves de ${g.name} para os de ${when(c.at)}? Os de agora viram uma cópia antes, para você poder desfazer.`, 'Voltar os saves')) act('restoreSaves', { game: g.id, copy: c.name }, 'Saves de volta.');
  },
  savesTo: () => withFolder('savesTo', {}, 'Escolha a pasta da segunda cópia dos saves', S.savesTo),
  savesToOff: () => act('savesToOff', {}, 'Parei a segunda cópia. O que já está lá continua lá.'),
  saves: () => call('open', { what: 'saves' }),
  nvidia: () => act('open', { what: 'nvidia' }), update: () => act('open', { what: 'update' }), gamebar: () => act('open', { what: 'gamebar' }), xbox: () => act('open', { what: 'xbox' }),
  newProfile: async () => {
    const from = profileOf(game()), copy = { id: crypto.randomUUID(), name: from.name + ' 2', values: { ...from.values } };
    await act('saveProfile', { profile: copy });
    act('useProfile', { game: game().id, profile: copy.id });
  },
  deleteProfile: async () => { const p = profileOf(game()); if (await ask(`Apagar o perfil ${p.name}? Os jogos dele passam para ${S.profiles.find(x => x !== p).name}.`, 'Apagar perfil')) act('deleteProfile', { profile: p.id }); },
  rumble: () => call('rumble'),
  near: async () => {
    const mine = nearby = { on: true, list: [] };
    redrawNear();
    try { await call('near'); } catch (e) { toast(e.message); if (nearby === mine) nearby = null; }
    mine.on = false;
    redrawNear();
  },
  nearOff: () => call('nearOff'),
  phonePair: async () => { S = await call('phonePair', {}); redrawNear(PHONE); },
  phoneStop: async () => { S = await call('phoneStop', {}); redrawNear(PHONE); },
  phoneForget: d => act('phoneForget', { phone: d.phone }),
  join: async d => {
    if (nearby.join) return;
    const mine = nearby, name = mine.list.find(x => x.id === d.device).name;
    mine.join = d.device;
    redrawNear();
    let bad;
    try { bad = await call('join', { device: d.device }); } catch (e) { bad = e.message; }
    mine.join = '';
    if (!bad && nearby === mine) nearby = null;
    toast(bad ?? `${name} conectado`, !bad);
    redrawNear();
  },
  upgrade: async () => {
    if (!newer.auto) return call('open', { what: 'release' }); // cópia portátil: baixa pelo navegador
    if (!await ask(`Instalar a versão ${newer.version}? O Windows pede permissão de administrador, e o launcher fecha e abre de novo sozinho.`, 'Instalar')) return;
    getting = 0;
    draw();
    try { await call('upgrade'); } catch (e) { toast(e.message); }
    getting = null;
    draw();
  },
};
let session, swapping; // a partida em andamento termina antes de outra começar, e nesse caso o relatório não aparece no meio
async function endGame() {
  S.job.ending = true;
  draw();
  try { await call('end'); } catch (e) { S.job.ending = false; toast(e.message); draw(); return false; }
  await session;
  return true;
}
async function work(m, done, extra) {
  const id = game().id;
  live[id] = {};
  const before = game().last?.at;
  S.job = { kind: m === 'play' ? 'play' : 'copy', game: id };
  if (m === 'play' && sheet) $('#sheet').close();
  draw();
  await act(m, { game: id, ...extra }, done);
  // o resultado da última partida fica visível só se algo precisa de atenção
  if (!Object.values(live[id]).some(s => s.state === 'warn')) live[id] = {};
  draw();
  // ao fechar o jogo, o relatório da partida abre sozinho
  if (m === 'play' && !swapping && !modal() && game()?.id === id && game().last && game().last.at !== before) openSheet('partidas');
}
let still, stillTimer; // jogo em que a passagem parou: só ele carrega o fundo grande
const vet = () => still && call('vet', { game: still }); // o antivírus já vai conferindo os arquivos do jogo na tela
function select(id) {
  if (id === game()?.id || playing()) return;
  gameId = localStorage.game = id;
  clearTimeout(stillTimer);
  stillTimer = setTimeout(() => { still = game()?.id; vet(); draw(); }, 140);
  draw();
}
function pass(step) {
  const next = S?.games[S.games.indexOf(game()) + step]; // rolar antes de a lista chegar não faz nada
  if (!next || playing()) return;
  select(next.id);
  if (document.activeElement.closest('#track')) $(`[data-game="${next.id}"]`).focus({ preventScroll: true });
}
function choose(name, v) {
  if (name === 'cortes') return setCuts(game(), some(game(), PRESETS.find(([id]) => id === v)[2]));
  if (name === 'wifi') return act('wifiOn', { on: v === 'on' }).then(() => v === 'on' && lookNets());
  if (name === 'segurar') return act('padHold', { ms: +v });
  if (name === 'bateria') return act('batteryProfile', { profile: v });
  if (name === 'big') return act('bigStart', { on: v === 'on' });
  if (name === 'fechado') return act('padAlways', { on: v === 'on' });
  if (name === 'perfil') { live[game().id] = {}; return act('useProfile', { game: game().id, profile: v }); }
  const p = profileOf(game());
  p.values[name] = v;
  act('saveProfile', { profile: p });
}

// Clicar numa lâmina traz o jogo para a frente; clicar na arte do jogo da frente prepara e abre.
let ahead; // jogo que estava na frente quando o clique começou
document.addEventListener('pointerdown', () => ahead = S && game()?.id, true);
document.addEventListener('focusin', e => { const id = e.target.dataset?.game; if (id) select(id); if (S) drawHints(); });
document.addEventListener('click', e => {
  const d = e.target.closest('button')?.dataset;
  if (!d) return;
  if (d.game) {
    select(d.game);
    if (e.detail && ahead !== d.game) return;
    if (S.job.kind === 'copy') toast('Espere a cópia terminar.');
    else if (running() === game()) actions.back();
    else game().found ? actions.play() : openSheet('arquivos');
  }
  else if (d.sheet) openSheet(d.sheet);
  else if (d.seg) choose(d.seg, d.v);
  else if (d.cut) toggleCut(d.cut);
  else if (d.shut) toggleShut(d.shut);
  else if (d.match) { match = +d.match; draw(); $('.plot')?.scrollIntoView({ block: 'nearest' }); }
  else actions[d.act]?.(d);
});
function keep(input) {
  if (input.id === 'wifiPass') { const pass = input.value; input.blur(); return pass && joinNet(joining, 'wifiJoin', { pass }); } // espaços contam numa senha
  const text = input.value?.trim();
  if (input.id === 'args') { input.blur(); return act('args', { game: game().id, args: text }, text ? 'Vale na próxima vez que o jogo abrir.' : 'O jogo volta a abrir sem opções.'); }
  if (!text) return;
  input.blur();
  if (input.id === 'name') { const { icon } = art[game().id] ?? {}; art[game().id] = icon ? { icon } : {}; return act('rename', { game: game().id, name: text }); }
  if (input.id === 'profileName') { const p = profileOf(game()); p.name = text; return act('saveProfile', { profile: p }); }
}
document.addEventListener('change', e => keep(e.target));
let wheelAt = 0;
$('#games').addEventListener('wheel', e => {
  if (!e.deltaY || e.timeStamp < wheelAt) return; // só para cima e para baixo: roda inclinada com defeito rola para o lado sem parar
  wheelAt = e.timeStamp + 140;
  pass(Math.sign(e.deltaY));
}, { passive: true });
addEventListener('resize', () => S && draw());

// relógio, e o cursor some enquanto só o controle é usado
const tick = () => $('#clock').textContent = new Date().toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
tick();
setInterval(tick, 5000);
let mouseTimer;
addEventListener('pointermove', e => {
  if (!e.movementX && !e.movementY) return; // trazer a janela para a frente gera um movimento de zero pontos
  document.body.classList.add('mouse');
  clearTimeout(mouseTimer);
  mouseTimer = setTimeout(() => S?.big && document.body.classList.remove('mouse'), 2500);
});

// ---- teclado e controle: o foco anda para o botão mais próximo na direção apertada ----
const modal = () => $('#ask[open]') ?? $('#pick[open]') ?? $('#cloud[open]') ?? $('#sheet[open]');
const target = () => modal() ? modal().querySelector('.body [aria-checked=true]:enabled, .part button:enabled, .service, [value=yes]') ?? modal().querySelector('button') : playing() ? $('.play:enabled') : $('.blade[aria-current=true]') ?? $('.play:enabled');
function move(dx, dy) {
  const from = document.activeElement, all = [...(modal() ?? document).querySelectorAll(':is(button, input):enabled:not([tabindex="-1"])')].filter(shown);
  if (!all.includes(from)) return target()?.focus();
  if (dy > 0 && from.closest('#track') && $('.play:enabled')) return $('.play').focus({ preventScroll: true });
  if (dx && from.closest('#track')) return (dx > 0 ? from.nextElementSibling : from.previousElementSibling)?.focus({ preventScroll: true });
  const a = from.getBoundingClientRect(), mid = r => [(r.left + r.right) / 2, (r.top + r.bottom) / 2], [x, y] = mid(a);
  let best, score = Infinity;
  for (const b of all) {
    const r = b.getBoundingClientRect(), [bx, by] = mid(r), along = (bx - x) * dx + (by - y) * dy;
    const gap = dy ? from.closest('.copies') || b.closest('.copies') ? 0 : Math.max(0, r.left - a.right, a.left - r.right) : Math.max(0, r.top - a.bottom, a.top - r.bottom);
    if (b === from || along < 4 || (dx && (gap || from.closest('#top') && !b.closest('#top'))) || (b.closest('#track') && (dy || from.closest('#track'))) || (dy && from.closest('.tabs') !== b.closest('.tabs'))) continue; // para cima e para baixo não troca de coluna
    const s = along + (dy ? gap * .3 + Math.abs(bx - x) * .05 : 0);
    if (s < score) [best, score] = [b, s];
  }
  if (!best && dy < 0) best = all.find(b => b.matches('.blade[aria-current=true]')); // o jogo ocupa a tela toda: para cima, só quando não há mais botão
  if (best?.closest('#track')) { const now = $('.blade[aria-current=true]'); best = dx > 0 ? now.nextElementSibling : now; }
  best?.focus({ preventScroll: !modal() });
}
const ARROWS = { ArrowUp: [0, -1], ArrowDown: [0, 1], ArrowLeft: [-1, 0], ArrowRight: [1, 0] };
document.addEventListener('keydown', e => {
  if (S && (e.key === 'F11' || e.key === 'Escape' && S.big && !modal())) { e.preventDefault(); return actions.big(); }
  if (!ARROWS[e.key] || !S || e.target.matches('input') && ARROWS[e.key][0]) return; // no campo de texto, os lados movem o cursor
  e.preventDefault();
  move(...ARROWS[e.key]);
});
const press = {
  0: () => { const f = document.activeElement; f?.matches('input') ? type(f) : f?.click(); },
  1: () => modal() ? modal().close() : running() && running() === game() && actions.end(),
  2: () => modal() || playing() || actions.settings(),
  3: () => { if (modal() || S.job.kind === 'copy' || playing() || !game()) return; const i = S.profiles.indexOf(profileOf(game())); choose('perfil', S.profiles[(i + 1) % S.profiles.length].id); },
  4: () => turn(-1), 5: () => turn(1),
  8: () => modal() || actions.big(),
  9: () => modal() || $('#page :is([data-act=play], [data-act=back]):enabled')?.click(),
  12: () => move(0, -1), 13: () => move(0, 1), 14: () => move(-1, 0), 15: () => move(1, 0),
};
// LB e RB passam jogos; com os ajustes abertos, passam de seção
function turn(step) {
  if (!modal()) return pass(step);
  const all = tabs().map(([id]) => id), next = all[all.indexOf(sheet) + step];
  if (next && modal() === $('#sheet')) openSheet(next);
}
const held = {};
let polled = 0;
function poll(now) {
  const passed = Math.min(now - polled, 100);
  polled = now;
  requestAnimationFrame(poll);
  const p = pad();
  if (padOn() === $('#hints').hidden) draw();
  if (!p) return;
  for (const el of document.querySelectorAll('[data-b]')) el.classList.toggle('on', !!p.buttons[el.dataset.b]?.pressed);
  const drawing = $('#pad');
  if (drawing) {
    drawing.querySelector('.ls').setAttribute('transform', `translate(${p.axes[0] * 8} ${p.axes[1] * 8})`);
    drawing.querySelector('.rs').setAttribute('transform', `translate(${p.axes[2] * 8} ${p.axes[3] * 8})`);
    for (const i of [6, 7]) drawing.querySelector(`.t${i}`).setAttribute('fill-opacity', p.buttons[i].value);
    const last = p.buttons.findIndex(b => b.pressed);
    if (last >= 0) $('#lastKey').textContent = BUTTONS[last];
  }
  const [x, y] = p.axes, stick = { 12: y < -.6, 13: y > .6, 14: x < -.6, 15: x > .6 }, down = b => p.buttons[b]?.pressed || stick[b];
  // com o botão Xbox apertado, os outros são atalhos do sistema; e o que já vinha apertado do jogo não vale aqui
  if (p.buttons[16]?.pressed || !document.hasFocus()) { for (const b in press) held[b] = down(b) ? Infinity : 0; return; }
  // o analógico direito rola a ficha: há trechos só de leitura, sem botão onde parar
  if (Math.abs(p.axes[3]) > .25) modal()?.querySelector('.body, .list')?.scrollBy(0, p.axes[3] * passed);
  for (const b in press) {
    if (!down(b)) { held[b] = 0; continue; }
    if (held[b] && (b < 12 && !(b === '2' && $('#pick').open) || now < held[b])) continue; // só as direções repetem ao segurar, e o X que apaga letras
    held[b] = now + (held[b] ? 110 : 380);
    document.body.classList.remove('mouse');
    (modal()?.pad?.[b] ?? press[b])();
  }
}

(async () => { S = await call('state'); if (S.os?.fresh) opening(); still = game()?.id; vet(); draw(); target()?.focus({ focusVisible: false, preventScroll: true }); requestAnimationFrame(poll); count(); scan(); if (await call('failing')) toast('O Windows anotou falhas de disco nas últimas 24 horas. Se for o HD dos jogos, confira o cabo e a porta USB e guarde uma cópia do que importa.'); look(); stores = await call('stores'); draw(); })();
