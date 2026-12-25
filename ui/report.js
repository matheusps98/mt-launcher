'use strict';
// Relatório das partidas. A faixa entre as duas linhas é a regularidade: quanto mais fina, mais liso o jogo.
const num = (v, digits = 0) => v.toLocaleString('pt-BR', { maximumFractionDigits: digits });
const span = s => s < 3600 ? `${Math.round(s / 60)} min` : `${Math.floor(s / 3600)} h ${Math.round(s % 3600 / 60)} min`;
function when(at) {
  const d = new Date(at), days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(at).setHours(0, 0, 0, 0)) / 864e5);
  return `${days === 0 ? 'hoje' : days === 1 ? 'ontem' : d.toLocaleDateString('pt-BR', { day: 'numeric', month: 'short' })} às ${d.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' })}`;
}

// Trechos seguidos, com o jogo na frente. As pausas ficam em branco.
function runs(line) {
  const all = [];
  line.forEach((v, i) => { if (v == null) return; if (line[i - 1] == null) all.push([]); all.at(-1).push([i, v]); });
  return all;
}
const ceiling = m => { const most = Math.max(...m.line); return [30, 60, 90, 120, 150, 180, 240, 300, 360].find(t => t >= most) ?? Math.ceil(most / 100) * 100; };
function curves(m, wide, tall, max) {
  const x = i => (m.line.length < 2 ? 0 : i / (m.line.length - 1) * wide).toFixed(1), y = v => (tall - Math.min(v, max) / max * tall).toFixed(1);
  const path = line => runs(line).map(r => 'M' + r.map(([i, v]) => `${x(i)} ${y(v)}`).join('L')).join('');
  const band = runs(m.line).map(r => 'M' + r.map(([i, v]) => `${x(i)} ${y(v)}`).join('L') + 'L' + r.toReversed().map(([i, v]) => `${x(i)} ${y(m.slow[i] ?? v)}`).join('L') + 'Z').join('');
  return `<path class="band" d="${band}"/><path class="slow" d="${path(m.slow)}"/><path class="fps" d="${path(m.line)}"/>`;
}

const recap = ({ last: m, played }) => `<button class="recap" data-sheet="partidas">${m.line.length ? `<svg viewBox="0 -2 150 40" aria-hidden="true">${curves(m, 150, 36, ceiling(m))}</svg>` : ''}
  <span><small>Última partida, ${when(m.at)}${played > m.seconds + 60 ? `. No total, ${span(played)}` : ''}</small><b>${m.fps ? `${num(m.fps)} FPS em ${span(m.seconds)}` : `${span(m.seconds)} de jogo`}</b></span></button>`;

const PLOT = { wide: 640, tall: 168, left: 34 };
function plot(m) {
  const { wide, tall, left } = PLOT, max = ceiling(m), step = max <= 60 ? 15 : max <= 120 ? 30 : max <= 150 ? 50 : max <= 180 ? 60 : max / 4;
  const rows = Array.from({ length: Math.floor(max / step) + 1 }, (_, i) => i * step), y = v => tall - v / max * tall;
  const paused = m.line.includes(null);
  return `<figure class="plot"><figcaption><span class="k fps">FPS</span><span class="k slow">1% mais lento</span>${paused ? '<span class="dim">Em branco: outro programa na frente</span>' : ''}</figcaption>
  <svg viewBox="0 -8 ${wide + left + 4} ${tall + 32}" role="img" aria-label="FPS ao longo da partida: média ${num(m.fps)}, 1% mais lento ${num(m.low)}">
    ${rows.map(v => `<path class="grid" d="M${left} ${y(v)}h${wide}"/><text x="${left - 8}" y="${y(v) + 4}">${v}</text>`).join('')}
    <g transform="translate(${left} 0)">${curves(m, wide, tall, max)}<text class="t" x="0" y="${tall + 20}">início</text><text x="${wide}" y="${tall + 20}">${span(m.span)}</text>
    <path class="cross" d="M0 0v${tall}" visibility="hidden"/></g></svg><output class="tip" hidden></output></figure>`;
}

// O que a partida sugere mudar, do mais útil para o menos.
const HELD = {
  limit: ['Limite de FPS', 'O jogo ficou no limite de FPS do perfil ou da tela. A placa de vídeo não precisou de mais que isso.'],
  gpu: ['Placa de vídeo', 'A placa de vídeo trabalhou no máximo na maior parte da partida. Para ter mais FPS, use um DLSS mais leve ou tire efeitos na Análise.'],
  cpu: ['Processador', 'O processador trabalhou no máximo na maior parte da partida. Baixar a imagem ajuda pouco: feche outros programas e, no menu do jogo, diminua multidões e distância de visão.'],
  other: ['Fora da placa', 'A placa de vídeo tinha folga. Quem segurou foi o processador, o V-Sync ou um limite no menu do próprio jogo, e baixar a imagem ajuda pouco.'],
};
function advice(m, g) {
  const p = profileOf(g), say = [], caps = S.settings.find(s => s.key === 'fps').options.map(o => +o.v);
  if (!m.fps) say.push('<p>O FPS não foi medido. Ele depende da permissão de administrador e do modo ultra ou do overlay ligado.</p>');
  if (HELD[m.held]) say.push(`<p>${HELD[m.held][1]}</p>`);
  if (m.free < 1) say.push(`<p>A memória livre chegou a ${num(m.free, 1)} GB. Feche o navegador e outros programas pesados antes de jogar.</p>`);
  if (m.profile.includes(', nível ') && g.tune?.note) say.push(`<p>${esc(g.tune.note)}</p>`);
  else if (m.fps && g.tunable && !tuning(g) && p.id !== 'puro') say.push(`<p>O launcher pode acertar a qualidade de ${esc(g.name)} para este PC: você escolhe o FPS, e ele muda sombras, texturas e efeitos até chegar lá.</p><button data-sheet="Imagem" class="btn">Escolher o FPS</button>`);
  if (m.fps && m.fps < 50 && p.id !== 'puro' && !['limit', 'cpu', 'other'].includes(m.held)) say.push(`<p>Ficou abaixo de 50 FPS. A análise mostra o que dá para tirar da imagem de ${esc(g.name)} para ele rodar melhor.</p><button data-sheet="analise" class="btn">Abrir a análise</button>`);
  const cap = caps.findLast(c => c && c <= (m.fps + m.low) / 2);
  if (S.gpu.name && m.fps && !tuning(g) && m.low < m.fps * .9 && value(p, 'fps') === '0' && cap) // o limite é do driver NVIDIA
    say.push(`<p>O FPS varia bastante. Um limite de ${cap} deve deixar o jogo mais liso e a placa mais fria. Vale para todos os jogos do perfil ${esc(p.name)}.</p>${btn('cap', `Limitar em ${cap} FPS`, 'btn', `data-cap="${cap}"`)}`);
  return say.length ? part('<div class="name">O que dá para melhorar</div>', ...say) : '';
}

const past = {}; // partidas já buscadas, por jogo
let match = 0, matchOf; // qual delas está no gráfico, e de que jogo
function matches(g) {
  if (matchOf !== g.id) { matchOf = g.id; match = 0; }
  if (!g.last) return [];
  if (past[g.id]?.[0]?.at === g.last.at) return past[g.id];
  call('matches', { game: g.id }).then(all => { past[g.id] = all; match = 0; draw(); });
  return past[g.id] = [g.last];
}
// Média de cada perfil, pesada pelo tempo jogado.
function byProfile(all) {
  const groups = Object.entries(Object.groupBy(all.filter(m => m.fps), m => m.profile));
  if (groups.length < 2) return groups.length && S.profiles.some(p => p.id === 'puro') ? part('<div class="name">Quanto o launcher ajuda?</div><p class="dim">Jogue o mesmo trecho uma vez com o perfil Sem otimização e outra com o seu. A comparação aparece aqui.</p>') : '';
  const rows = groups.map(([name, list]) => {
    const time = list.reduce((t, m) => t + m.seconds, 0), mean = key => list.reduce((t, m) => t + m[key] * m.seconds, 0) / time;
    return { name, time, fps: mean('fps'), low: mean('low'), stutters: mean('stutters') };
  }).sort((a, b) => b.low - a.low);
  return part('<div class="name">Comparação entre perfis</div><p class="dim">Média das partidas medidas, do 1% mais alto para o mais baixo.</p>',
    `<div class="log"><div class="cols"><span>Perfil</span><span>Jogado</span><span>FPS</span><span>1%</span><span>Travadas</span></div>${rows.map(r =>
      `<div><span>${esc(r.name)}</span><span>${span(r.time)}</span><span>${num(r.fps)}</span><span>${num(r.low)}</span><span>${num(r.stutters, 1)}</span></div>`).join('')}</div>`);
}
function matchSheet(g) {
  const all = matches(g), m = all[match] ?? all[0];
  if (!m) return ['Partidas', part(`<p>Nenhuma partida de ${esc(g.name)} medida ainda.</p><p class="dim">Abra o jogo por aqui e jogue por pelo menos um minuto. Ao fechar, o FPS, as travadas e as temperaturas aparecem nesta ficha.</p>`)];
  const fact = (name, text, warn) => `<li${warn ? ' class="warn"' : ''}><small>${name}</small><b>${text}</b></li>`;
  const at = when(m.at);
  return ['Partidas', part(`<p>${at[0].toUpperCase() + at.slice(1)}, ${span(m.seconds)} de jogo. Perfil ${esc(m.profile)}.</p>`,
      `<ul class="facts">${m.fps ? fact('FPS médio', num(m.fps)) + fact('1% mais lento', num(m.low)) + fact('Travadas', `${num(m.stutters, 1)}/min`) : ''}${m.gpu > 0 ? fact('Placa, máx.', m.gpu + '°', m.gpu >= 86) : ''}${m.cpu ? fact('Processador, máx.', m.cpu + '°', m.cpu >= 96) : ''}${fact('Memória livre, mín.', num(m.free, 1) + ' GB', m.free < 1)}${HELD[m.held] ? fact('Segurou o FPS', HELD[m.held][0]) : ''}${fact('Total neste jogo', span(g.played))}</ul>`,
      m.line.length > 1 ? plot(m) : '')
    + (m === all[0] ? advice(m, g) : '')
    + byProfile(all)
    + (all.length > 1 ? part('<div class="name">Partidas anteriores</div><p class="dim">Escolha uma para ver no gráfico.</p>',
      `<div class="log"><div class="cols"><span>Quando</span><span>Perfil</span><span>FPS</span><span>1%</span><span>Travadas</span></div>${all.map((x, i) =>
        `<button data-match="${i}" aria-pressed="${x === m}"><span>${when(x.at)}</span><span>${esc(x.profile)}</span><span>${x.fps ? num(x.fps) : '--'}</span><span>${x.low ? num(x.low) : '--'}</span><span>${x.fps ? num(x.stutters, 1) : '--'}</span></button>`).join('')}</div>`) : '')];
}

// Passar o mouse mostra os valores daquele instante.
document.addEventListener('pointermove', e => {
  const svg = e.target.closest?.('.plot svg'), old = document.querySelector('.plot .tip:not([hidden])');
  if (!svg) { if (old) { old.hidden = true; document.querySelector('.plot .cross').setAttribute('visibility', 'hidden'); } return; }
  const g = game(), m = matches(g)[match] ?? g.last, r = svg.getBoundingClientRect(), scale = r.width / svg.viewBox.baseVal.width;
  const at = Math.max(0, Math.min(1, ((e.clientX - r.left) / scale - PLOT.left) / PLOT.wide)), i = Math.round(at * (m.line.length - 1)), x = i / (m.line.length - 1) * PLOT.wide;
  const cross = svg.querySelector('.cross'), tip = svg.parentElement.querySelector('.tip');
  cross.setAttribute('transform', `translate(${x} 0)`);
  cross.setAttribute('visibility', 'visible');
  tip.hidden = false;
  tip.innerHTML = m.line[i] == null ? 'Outro programa na frente' : `<span class="k fps"><b>${m.line[i]}</b> FPS</span><span class="k slow"><b>${m.slow[i] ?? '--'}</b> no 1%</span>`;
  tip.style.left = `${Math.max(0, Math.min(r.width - tip.offsetWidth, (x + PLOT.left) * scale - tip.offsetWidth / 2))}px`;
});
