'use strict';
// Quando o launcher é a interface do sistema (S.os existe), estas fichas entram no lugar das do Windows.
const OSTABS = ['rede', 'bluetooth', 'som', 'energia'];
let nets, joining = ''; // redes por perto, e a que está sendo conectada ou esperando a senha
const netText = () => S.os.wifi.name || (S.os.wifi.wired ? 'Cabo' : !S.os.wifi.has ? 'Sem adaptador' : S.os.wifi.on ? 'Desconectado' : 'Desligado');
const sink = () => S.os.sound.sinks.find(s => s.id === S.os.sound.now) ?? S.os.sound.sinks[0];

function osTags(g) {
  const bt = S.os.bt.known.filter(d => d.on), s = sink();
  return [
    ...(g ? [['Imagem', 'Imagem', value(profileOf(g), 'fps') === '0' ? 'Sem limite' : label(profileOf(g), 'fps') + ' FPS'], ['Overlay', 'Overlay', label(profileOf(g), 'ov')], ['arquivos', 'Este jogo', g.stuck ? 'Sem resposta' : g.found ? g.drive : 'Não achei', !g.found]] : []),
    ['controle', 'Controle', padText()],
    ['rede', 'Rede', netText(), !S.os.wifi.name && !S.os.wifi.wired],
    ['bluetooth', 'Bluetooth', !S.os.bt.has ? 'Sem adaptador' : bt.length ? bt.map(d => d.name).join(', ') : 'Nada conectado'],
    ['som', 'Som', !s ? 'Sem saída' : s.mute ? 'Mudo' : s.volume + '%'],
    ['energia', 'Sistema', 'Desligar'],
  ];
}

const row = (act, name, side, data = '') => `<button data-file data-act="${act}" ${data}><span>${esc(name)}</span><span>${side}</span></button>`;
const OSSHEETS = {
  rede: () => {
    const w = S.os.wifi, wait = nets?.find(n => n.ssid === joining);
    return ['Rede', part(`<p>${w.wired ? 'Conectado por cabo.' : w.name ? `Conectado em ${esc(w.name)}.` : 'Sem conexão.'}</p>`,
      !w.has ? '<p class="locked">Não achei um adaptador Wi-Fi neste PC. Use o cabo de rede ou um adaptador Wi-Fi USB.</p>' : seg('wifi', [{ v: 'on', label: 'Wi-Fi ligado' }, { v: 'off', label: 'Desligado' }], w.on ? 'on' : 'off'))
      + (!w.has || !w.on ? '' : part('<div class="name">Redes por perto</div>',
        wait && !wait.busy ? `<p>Senha de ${esc(wait.ssid)}. Escreva e aperte Enter.</p><div class="row"><input type="text" id="wifiPass" aria-label="Senha de ${esc(wait.ssid)}" maxlength="63" spellcheck="false" autocomplete="off">${btn('wifiCancel', 'Cancelar', 'btn quiet')}</div>` : '',
        !nets ? '<p role="status">Procurando redes…</p>' : nets.length ? `<div class="list near">${nets.map(n => row('wifiPick', n.ssid, n.busy ? 'Conectando…' : n.on ? 'Conectado' : `${n.known ? 'Guardada, ' : n.locked ? '' : 'Aberta, '}${n.signal}%`, `data-ssid="${esc(n.ssid)}" ${nets.some(x => x.busy) ? 'disabled' : ''}`)).join('')}</div>` : '<p>Nenhuma rede por perto.</p>',
        `<div class="row">${btn('wifiLook', 'Procurar de novo', 'btn', nets ? '' : 'disabled')}${w.name ? btn('wifiForget', `Esquecer ${esc(w.name)}`, 'btn quiet') : ''}</div>`))];
  },
  bluetooth: () => {
    const b = S.os.bt;
    return ['Bluetooth', !b.has ? part('<p class="locked">Não achei Bluetooth neste PC. Um adaptador USB resolve. Controle por cabo USB funciona sem ele.</p>')
      : part('<div class="name">Seus aparelhos</div>', b.known.length ? `<ul class="phones">${b.known.map(d => `<li><span>${esc(d.name)}, ${d.on ? `conectado${d.battery != null ? `, bateria em ${d.battery}%` : ''}` : 'desligado ou longe'}</span>${btn('btForget', 'Esquecer', 'btn quiet', `data-device="${esc(d.id)}"`)}</li>`).join('')}</ul>` : '<p>Nenhum ainda.</p>')
      + part('<div class="name">Conectar outro</div><p class="dim">Vale para controle, fone, teclado e mouse. Ponha o aparelho em modo de parear: no controle do Xbox, segure o botão de cima, perto da entrada do cabo, até a luz piscar rápido.</p>',
        nearby?.list.length ? `<div class="list near">${nearby.list.map(d => row('join', d.name, nearby.join === d.id ? 'Conectando…' : 'Conectar', `data-device="${esc(d.id)}"`)).join('')}</div>` : '',
        nearby && !nearby.on && !nearby.list.length ? '<p>Nada em modo de parear por perto.</p>' : '',
        nearby?.on ? `<div class="row"><p role="status">Procurando…</p>${btn('nearOff', 'Parar', 'btn quiet')}</div>` : nearby?.join ? '' : btn('near', nearby ? 'Procurar de novo' : 'Procurar aparelhos'))];
  },
  som: () => {
    const all = S.os.sound.sinks, s = sink();
    return ['Som', !s ? part('<p class="locked">Nenhuma saída de som. Confira se a TV, o monitor ou a caixa está ligada.</p>')
      : part(`<div class="name">Volume: ${s.mute ? 'mudo' : s.volume + '%'}</div><progress max="100" value="${s.mute ? 0 : s.volume}"></progress>`, `<div class="row">${btn('volume', 'Baixar', 'btn', 'data-by="-5"')}${btn('volume', 'Aumentar', 'btn', 'data-by="5"')}${btn('mute', s.mute ? 'Devolver o som' : 'Tirar o som', 'btn quiet')}</div>`)
      + part('<div class="name">Por onde sai</div>', `<div class="list near">${all.map(x => row('sink', x.name, x === s ? 'Em uso' : 'Usar', `data-sink="${esc(x.id)}"`)).join('')}</div>`)];
  },
  energia: () => ['Sistema', part('<div class="name">Este PC agora</div>', ['cpu', 'memory', 'disk'].map(k => `<div class="meter" data-meter="${k}"><span>${{ cpu: 'Processador', memory: 'Memória', disk: 'Disco do PC' }[k]}</span><b></b><i></i></div>`).join(''))
    + part(`<div class="row">${btn('power', 'Desligar', 'btn', 'data-what="off"')}${btn('power', 'Reiniciar', 'btn', 'data-what="restart"')}${btn('power', 'Suspender', 'btn', 'data-what="sleep"')}</div>`)
    + part('<div class="name">Área de trabalho</div><p class="dim">Abre o ambiente comum do Bazzite, com navegador e arquivos. Ao reiniciar, o PC volta para cá.</p>', btn('power', 'Ir para a área de trabalho', 'btn', 'data-what="desktop"'))],
  controle: () => ['Controle', part(PADSVG, `<p>${padOn() ? 'Aperte os botões: o desenho acompanha.' : 'Nenhum controle respondendo. Ligue um por cabo USB ou em Bluetooth, ou use o do celular, e aperte qualquer botão.'} <b id="lastKey" aria-live="polite"></b></p>`)
    + phonePart()
    + part('<div class="name">Botão Xbox</div><p class="dim">Com um jogo aberto, um toque vai à tela inicial e outro volta ao jogo. No teclado do celular, a tecla Windows faz o mesmo. Segurar finaliza o jogo, e o que não foi salvo se perde.</p>',
      seg('segurar', [{ v: '3000', label: 'Segurar 3 s' }, { v: '5000', label: 'Segurar 5 s' }, { v: '0', label: 'Desligado' }], String(S.pad.hold)))],
  arquivos: g => {
    const busy = S.job.kind ? 'disabled' : '';
    return ['Este jogo', part(`<p>${g.found ? `${esc(g.root)}, ${gb(g.size)}` : `Não achei o jogo em ${esc(g.root)}. Conecte o HD ou aponte a nova pasta.`}</p>`, btn('relocate', g.found ? 'Trocar pasta' : 'Apontar pasta', 'btn', busy))
      + part('<p class="dim">A capa é procurada na Steam por este nome. Se vier errada, corrija o nome.</p>', `<input type="text" id="name" aria-label="Nome do jogo" value="${esc(g.name)}" maxlength="80">`)
      + part(`<p>Abre ${esc(g.exe)}</p>`, `<div class="row">${btn('exe', 'Trocar executável', 'btn', busy)}${btn('remove', 'Tirar da lista', 'btn quiet', busy)}</div>`)
      + part('<div class="name">Opções de abertura</div><p class="dim">Texto que o jogo recebe ao abrir. Cada jogo aceita as suas: em muitos feitos na Unreal, -dx11 troca para o DirectX 11, que costuma ir melhor no vídeo integrado.</p>', `<input type="text" id="args" aria-label="Opções de abertura" value="${esc(g.args)}" maxlength="300" spellcheck="false" placeholder="Nenhuma">`)
      + savesPart(g, busy)];
  },
};

// ---- estado do PC, enquanto a ficha está aberta ----
let health, looking;
async function lookHealth() {
  const mine = looking = {};
  for (let ms = 500; looking === mine && sheet === 'energia'; ms = 2000) {
    try { health = await call('health'); } catch { return; }
    drawHealth();
    await new Promise(r => setTimeout(r, ms)); // o uso do processador é a diferença entre duas leituras: a segunda vem logo
  }
}
function drawHealth() {
  if (!health) return;
  const { cpu, heat, memory: m, disk: d } = health;
  for (const [k, part, text] of [['cpu', cpu / 100, `${cpu}%${heat != null ? `, ${heat} °C` : ''}`], ['memory', m.used / m.total, `${gb(m.used)} de ${gb(m.total)}`], ['disk', d.used / d.total, `${gb(d.total - d.used)} livres`]]) {
    const el = $(`[data-meter=${k}]`);
    if (!el) return;
    el.style.setProperty('--v', part.toFixed(3));
    el.classList.toggle('full', part > .9 || k === 'cpu' && heat >= 85);
    el.querySelector('b').textContent = text;
  }
}

// ---- abertura, só quando o PC liga: não prende a tela, que já responde por baixo ----
function opening() {
  const b = $('#boot'), ease = 'cubic-bezier(.2,.8,.2,1)', [cold, hot] = b.querySelectorAll('i');
  if (calm.matches) return;
  b.hidden = false;
  const bar = (el, delay) => el.animate([{ transform: 'translateX(-70vw) skewX(-9deg)' }, { transform: 'translateX(120vw) skewX(-9deg)' }], { duration: 900, delay, easing: 'cubic-bezier(.6,0,.3,1)', fill: 'both' });
  bar(cold, 100);
  bar(hot, 240);
  b.querySelector('img').animate([{ opacity: 0, transform: 'skewX(-24deg) scale(.7)' }, {}], { duration: 520, delay: 380, easing: ease, fill: 'backwards' });
  b.querySelector('b').animate([{ opacity: 0, letterSpacing: '.5em' }, {}], { duration: 620, delay: 560, easing: ease, fill: 'backwards' });
  b.animate([{ clipPath: 'polygon(0 0, 120% 0, 104% 100%, 0 100%)' }, { clipPath: 'polygon(0 0, 0 0, -16% 100%, 0 100%)' }], { duration: 620, delay: 1500, easing: 'cubic-bezier(.7,0,.2,1)', fill: 'both' }).onfinish = () => b.hidden = true;
}

async function lookNets() {
  nets = null;
  draw();
  try { nets = await call('wifi'); } catch (e) { nets = []; toast(e.message); }
  redrawNear('[data-act^=wifi]'); // a lista já aparece; o nome da rede atual vem em seguida
  S = await call('state');
  redrawNear('[data-act^=wifi]');
}
async function joinNet(ssid, m, a = {}) {
  const n = nets?.find(n => n.ssid === ssid);
  if (!n || n.busy) return;
  n.busy = true;
  redrawNear('[data-act^=wifi], #wifiPass');
  try { S = await call(m, { ssid, ...a }); toast(`Conectado em ${ssid}`, true); joining = ''; }
  catch (e) { toast(e.message); }
  await lookNets();
}
Object.assign(actions, {
  wifiLook: lookNets,
  wifiCancel: () => { joining = ''; draw(); },
  wifiForget: async () => { if (await ask(`Esquecer ${S.os.wifi.name}? Para voltar, será preciso a senha.`, 'Esquecer')) { await act('wifiForget', { ssid: S.os.wifi.name }); lookNets(); } },
  wifiPick: d => {
    const n = nets.find(n => n.ssid === d.ssid);
    if (n.on) return;
    if (n.known) return joinNet(n.ssid, 'wifiJoin');
    if (n.company) return toast('Redes de empresa ou escola, com usuário e senha, ainda não funcionam aqui.');
    if (!n.locked) return joinNet(n.ssid, 'wifiOpen');
    joining = n.ssid;
    draw();
    $('#wifiPass').focus();
    if (byPad()) type($('#wifiPass'));
  },
  btForget: d => act('btForget', { device: d.device }),
  volume: d => act('volume', { to: sink().volume + +d.by }), // o programa segura entre 0 e 100
  mute: () => act('mute', {}),
  sink: d => act('sink', { sink: d.sink }),
  power: async d => {
    const [text, yes] = { off: ['Desligar o PC?', 'Desligar'], restart: ['Reiniciar o PC?', 'Reiniciar'], sleep: ['Suspender o PC?', 'Suspender'], desktop: ['Sair do MT OS e abrir a área de trabalho?', 'Abrir'] }[d.what];
    if (await ask(S.job.kind ? `${text} O jogo aberto fecha, e o que não foi salvo se perde.` : text, yes)) call('power', { what: d.what }).catch(e => toast(e.message));
  },
});
