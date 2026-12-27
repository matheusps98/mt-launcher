'use strict';
// Para quem está só com o controle: escrever e escolher pastas sem o teclado e sem a janela do Windows.
const byPad = () => document.body.matches('.pad:not(.mouse)');
const ownPicker = () => S.os || byPad(); // no sistema próprio não há outra janela para escolher pastas
const LETTERS = [['1234567890', 'qwertyuiop', 'asdfghjklç', 'zxcvbnm-._'], ['áàâãéêíóôõ', 'ú/\\:;=,"\'+', '()[]{}&@#%', '!?$*<>|~^`']];

// escreve num campo de texto; o valor só vale ao apertar Pronto
function type(input) {
  const d = $('#pick'), { id, maxLength } = input;
  let text = input.value, big = !text && !['args', 'wifiPass'].includes(id), page = 0;
  const show = () => {
    d.querySelector('output').textContent = text;
    for (const b of d.querySelectorAll('[data-k]')) b.textContent = big ? b.dataset.k.toUpperCase() : b.dataset.k;
    d.querySelector('[data-do=big]').ariaPressed = big;
  };
  const doing = {
    big: () => big = !big,
    page: () => { page = 1 - page; lay(); d.querySelector('[data-do=page]').focus(); },
    space: () => put(' '),
    erase: () => text = text.slice(0, -1),
    done: async () => {
      d.close();
      const to = $('#' + id);
      to.value = text;
      await keep(to);
      $('#' + id)?.focus({ preventScroll: true });
    },
  };
  const put = c => { if (text.length < maxLength) [text, big] = [text + (big ? c.toUpperCase() : c), big && c === ' ']; };
  const act = what => { const done = doing[what](); if (d.open) show(); return done; };
  const lay = () => d.innerHTML = `<h2 id="pickTitle">${esc(input.ariaLabel)}</h2><output></output>
    <div class="keys">${LETTERS[page].flatMap(row => [...row]).map(c => `<button data-k="${esc(c)}" class="btn"></button>`).join('')}</div>
    <div class="row">${btn('', 'Maiúscula', 'btn', 'data-do="big"')}${btn('', page ? 'Letras' : 'Acentos e sinais', 'btn', 'data-do="page"')}${btn('', key(3) + 'Espaço', 'btn', 'data-do="space"')}${btn('', key(2) + 'Apagar', 'btn', 'data-do="erase"')}${btn('', key(9) + 'Pronto', 'btn', 'data-do="done"')}${btn('', key(1) + 'Cancelar', 'btn quiet', 'data-do="cancel"')}</div>`;
  doing.cancel = () => d.close();
  d.pad = { 1: doing.cancel, 2: () => act('erase'), 3: () => act('space'), 9: () => act('done') };
  d.onclick = e => { const b = e.target.closest('button')?.dataset; if (b?.k) { put(b.k); show(); } else if (b?.do) act(b.do); };
  d.onclose = null;
  lay();
  show();
  d.showModal();
  d.querySelector('[data-k=q]').focus();
}

// Escolhe uma pasta, ou um executável, um nível por vez. Devolve o caminho, ou undefined se a pessoa desistir.
function folder(title, from, exe) {
  const d = $('#pick');
  let at, got, busy, gone;
  const lay = (where, places) => d.innerHTML = `<h2 id="pickTitle">${title}</h2><p class="dim">${esc(where)}</p>
    <div class="row">${exe || !at?.path ? '' : btn('', key(9) + 'Escolher esta pasta', 'btn', 'data-do="use"')}${at?.path ? btn('', key(1) + 'Voltar', 'btn', 'data-do="up"') : ''}${btn('', (at?.path ? '' : key(1)) + 'Cancelar', 'btn quiet', 'data-do="cancel"')}</div>
    <div class="list">${places}</div>`;
  const go = async path => {
    if (busy) return;
    busy = true;
    const was = at?.path;
    if (d.open) d.querySelector('p').textContent = 'Abrindo'; else { lay('Procurando os discos', ''); d.showModal(); } // um HD parado leva alguns segundos para responder
    try { at = await call('folders', { path, exe }); } catch (e) { toast(e.message); at ??= await call('folders', { path: '', exe }); }
    busy = false;
    if (gone) return;
    lay(at.path || 'Este computador', at.places.map(p => `<button data-path="${esc(p.path)}" ${p.file ? 'data-file' : ''}>${esc(p.name)}</button>`).join('') || '<p class="dim">Nenhuma pasta aqui dentro.</p>');
    ([...d.querySelectorAll('.list button')].find(b => b.dataset.path === was) ?? d.querySelector('.list button') ?? d.querySelector('button')).focus();
  };
  const doing = { use: () => { if (at?.path && !exe && !busy) { got = at.path; d.close(); } }, up: () => at?.path ? go(at.up) : d.close(), cancel: () => d.close() };
  d.pad = { 1: doing.up, 9: doing.use };
  d.onclick = e => {
    const b = e.target.closest('button')?.dataset;
    if (b?.do) doing[b.do]();
    else if (b && 'file' in b) { got = b.path; d.close(); }
    else if (b?.path) go(b.path);
  };
  return new Promise(ok => { d.onclose = () => { gone = true; ok(got); }; go(from); });
}

// pede ao programa algo que precisa de uma pasta: com mouse, quem pergunta é a janela do Windows
async function withFolder(m, a, title, from = '', exe = false) {
  if (ownPicker() && !(a.path = await folder(title, from, exe))) return;
  return act(m, a);
}
