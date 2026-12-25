'use strict';
// Análise do jogo: o motor, o que dá para tirar dele e quanto a imagem perde.
const found = {}; // o que o programa descobriu, por jogo
const TIERS = [, ['Quase não muda a imagem', 'Pode ligar sem medo.'], ['Muda um pouco', 'Dá para notar se você parar para olhar.'], ['Muda muito', 'Para o jogo rodar onde não rodaria.']];
// Em vídeo integrado, a resolução rende mais que todos os outros cortes juntos. Por isso os dois últimos baixam a da tela.
const PRESETS = [['nada', 'Nada', () => false], ['leve', 'Sem perder imagem', c => c.cost === 1], ['fraco', 'PC fraco', c => c.cost <= 2 || c.id === 'screen'], ['massa', 'Massa de modelar', () => true]];
const some = (g, pick) => S.cuts.filter(c => found[g.id]?.cuts?.includes(c.id) && pick(c)).map(c => c.id);

async function analyze(g) {
  g.fresh = false;
  try { found[g.id] = await call('analyze', { game: g.id }); } catch (e) { found[g.id] = { error: e.message }; }
  if (sheet === 'analise') draw();
}
function setCuts(g, cuts) { g.cuts = cuts; draw(); return act('cuts', { game: g.id, cuts }); }
function toggleCut(id) { const g = game(); setCuts(g, g.cuts.includes(id) ? g.cuts.filter(c => c !== id) : [...g.cuts, id]); }

function analysisSheet(g) {
  const f = found[g.id], fact = (name, text) => `<li><small>${name}</small><b>${text}</b></li>`;
  const go = btn('play', ic('play') + 'Jogar', 'btn go', !g.found || S.job.kind === 'copy' || running() === g ? 'disabled' : '');
  if (f?.error) return ['Análise', part(`<p class="locked">${esc(f.error)}</p>`, go)];
  if (!f) return ['Análise', part(`<p>Analisando ${esc(g.name)}</p><progress></progress><p class="dim">O launcher olha a pasta do jogo para saber o que dá para tirar dele. Num HD externo, isso leva alguns segundos.</p>`,
    `<div class="row">${btn('', 'Analisando', 'btn go', 'disabled')}${g.found ? btn('play', 'Jogar sem esperar', 'btn quiet') : ''}</div>`)];
  const can = S.cuts.filter(c => f.cuts.includes(c.id)), cant = S.cuts.filter(c => !f.cuts.includes(c.id)), on = can.filter(c => g.cuts.includes(c.id));
  const strong = f.vram >= 3, tip = strong ? 'leve' : 'fraco', same = pick => { const want = some(g, pick); return want.length === on.length && want.every(id => g.cuts.includes(id)); };
  const presets = PRESETS.filter(([id, , pick], i) => id === 'nada' || some(g, pick).length && (id !== 'massa' || some(g, pick).join() !== some(g, PRESETS[i - 1][2]).join())).map(([id, name]) => ({ v: id, label: name + (id === tip ? ' (sugerido)' : '') }));
  const tier = cost => {
    const list = can.filter(c => c.cost === cost);
    return list.length ? part(`<div><div class="name">${TIERS[cost][0]}</div><p class="dim">${TIERS[cost][1]}</p></div>`,
      `<div class="cuts">${list.map(c => `<button class="cut" data-cut="${c.id}" aria-pressed="${g.cuts.includes(c.id)}"><b>${esc(c.name)}</b><span>${esc(c.help)}</span></button>`).join('')}</div>`) : '';
  };
  return ['Análise', part(`<ul class="facts">${fact('Motor do jogo', esc(f.engine))}${fact('Placa deste PC', f.vram < 1.5 ? 'Vídeo integrado' : num(f.vram, 0) + ' GB')}${fact('Dá para tirar', `${can.length} de ${S.cuts.length}`)}${fact('Ligados', on.length)}</ul>`,
      f.why ? `<p class="locked">${esc(f.why)}</p>` : '',
      presets.length > 1 ? `<p>${strong ? 'Sua placa tem folga para a maioria dos jogos. Comece sem perder imagem e só tire mais se o FPS ficar baixo.' : 'Neste PC, comece por PC fraco. Se ainda ficar lento, passe para Massa de modelar.'}</p>` + seg('cortes', presets, PRESETS.find(([, , pick]) => same(pick))?.[0]) : '',
      profileOf(g).id === 'puro' ? '<p class="locked">O perfil Sem otimização ignora estes cortes. Troque de perfil para usá-los.</p>' : '',
      `<div class="row">${go}<span class="dim">Os cortes valem só para ${esc(g.name)}, na próxima vez que ele abrir.</span></div>`)
    + tier(1) + tier(2) + tier(3)
    + (cant.length && can.length > 1 ? part(`<p class="dim">Este jogo não deixa mudar: ${esc(cant.map(c => c.name.replace(/^(Tirar|Simplificar|Menos) /, '').toLowerCase()).join(', '))}.</p>`) : '')
    + (g.tuned ? part('<p class="dim">O launcher guardou uma cópia dos ajustes de antes.</p>', btn('untune', 'Voltar aos ajustes originais', 'btn quiet')) : '')];
}
