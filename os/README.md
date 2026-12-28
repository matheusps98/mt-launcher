# MT OS

Um Bazzite no modo console em que o PC liga direto na tela do MT Launcher, sem Steam e sem área de trabalho carregada. Feito para vídeo Intel ou AMD.

**Ainda não foi testado num PC de verdade.** Use um PC ou disco sem nada importante: instalar apaga o disco escolhido.

## Instalar

1. No GitHub, rode "Compilar ISO do MT OS" em Actions e baixe o `mt-os-iso` do resultado. Ele fica guardado por 7 dias.
2. Extraia o `mt-os.iso` e grave-o num pendrive de 8 GB ou mais. Isso apaga o pendrive.
3. Ligue o PC pelo pendrive e instale. O sistema inteiro vai na ISO: não precisa de internet.
4. Ao reiniciar, se aparecer uma tela azul, escolha "Enroll MOK" e use a senha `universalblue`. É o registro da chave para o Secure Boot.

Quem já tem o Bazzite pode trocar sem reinstalar, com `sudo bootc switch ghcr.io/matheusps98/mt-os:latest` e reiniciando.

Se uma atualização der errado, escolha a entrada anterior no menu de inicialização, ou volte com `sudo bootc rollback` e reinicie.

## Celular como controle

Serve para um PC sem Bluetooth. Ligue o controle no celular, abra nele o aplicativo MT Launcher e, no PC, vá em Ajustes > Controle > Mostrar o código. Os dois precisam estar na mesma rede; o PC pode estar no cabo. O celular também vira mouse e teclado, e a tecla Windows dele alterna entre o jogo e o launcher.

O teclado do sistema é o brasileiro (ABNT2). Para outro, troque `XKB_DEFAULT_LAYOUT` no arquivo da sessão; o texto digitado no celular conta com o brasileiro.

## Partes

- `Containerfile`: a imagem, feita sobre a `bazzite-deck`.
- `iso.toml`: as respostas do instalador, usadas por `../.github/workflows/iso.yml`.
- `files/`: a sessão, que abre o gamescope com o launcher dentro.
- `../linux/`: o programa. Usa a mesma tela do Windows, em `../ui/`.
- `../.github/workflows/sistema.yml`: compila e publica a imagem.

Se um jogo não abrir, o motivo fica em `~/.local/share/mt-os/ultimo-jogo.log`.
