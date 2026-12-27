'use strict';
// No sistema próprio, a página roda num Chromium comum e fala com o programa por um WebSocket. No Windows, quem faz isso é o WebView2.
if (!window.chrome?.webview) {
  document.title = document.querySelector('#top b').textContent = 'MT OS';
  const heard = [], queue = [];
  let ws;
  // só depois de tudo carregado: system.js vem depois de app.js, e uma resposta não pode chegar antes dele
  addEventListener('load', () => {
    ws = new WebSocket(`ws://${location.host}/ws${location.search}`);
    ws.onopen = () => queue.splice(0).forEach(m => ws.send(m));
    ws.onmessage = e => { const data = JSON.parse(e.data); heard.forEach(f => f({ data })); };
  });
  (window.chrome ??= {}).webview = {
    postMessage: o => { const m = JSON.stringify(o); ws?.readyState === 1 ? ws.send(m) : queue.push(m); },
    addEventListener: (_, f) => heard.push(f),
  };
}
