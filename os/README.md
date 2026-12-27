# MT OS

Um Bazzite no modo console em que o PC liga direto na tela do MT Launcher, sem Steam e sem área de trabalho carregada. Feito para vídeo Intel ou AMD.

**Ainda não foi testado num PC de verdade.** Use um PC ou disco sem nada importante: instalar o Bazzite apaga o disco escolhido.

## Instalar

1. Grave num pendrive o instalador do Bazzite para vídeo Intel ou AMD, modo console: `bazzite-deck-stable-live-amd64.iso`, de [bazzite.gg](https://bazzite.gg). Ligue o PC por ele e instale.
2. No Bazzite, vá para a área de trabalho, abra o terminal e troque para esta imagem:

   ```
   sudo bootc switch ghcr.io/matheusps98/mt-os:latest
   ```
3. Reinicie. Se algo der errado, escolha a entrada anterior no menu de inicialização, ou volte com `sudo bootc rollback` e reinicie.

## Celular como controle

Serve para um PC sem Bluetooth. Ligue o controle no celular, abra nele o aplicativo MT Launcher e, no PC, vá em Ajustes > Controle > Mostrar o código. Os dois precisam estar na mesma rede; o PC pode estar no cabo. O celular também vira mouse e teclado, e a tecla Windows dele alterna entre o jogo e o launcher.

O teclado do sistema é o brasileiro (ABNT2). Para outro, troque `XKB_DEFAULT_LAYOUT` no arquivo da sessão; o texto digitado no celular conta com o brasileiro.

## Partes

- `Containerfile`: a imagem, feita sobre a `bazzite-deck`.
- `files/`: a sessão, que abre o gamescope com o launcher dentro.
- `../linux/`: o programa. Usa a mesma tela do Windows, em `../ui/`.
- `../.github/workflows/sistema.yml`: compila e publica a imagem.

Se um jogo não abrir, o motivo fica em `~/.local/share/mt-os/ultimo-jogo.log`.
