<img src="ui/icon.svg" width="96" alt="">

# MT Launcher

Launcher de jogos para Windows que prepara o PC antes de abrir cada jogo. Feito para quem guarda os jogos num HD externo.

**[Baixar o instalador](https://github.com/matheusps98/mt-launcher/releases/latest/download/MT-Launcher-Setup.exe)** (Windows 10 ou 11, 64 bits)

O instalador não tem assinatura digital, então o Windows pode mostrar "O Windows protegeu o computador". Ele é compilado pelo próprio GitHub a partir deste código: veja em [Actions](https://github.com/matheusps98/mt-launcher/actions).

## O que ele faz ao apertar Jogar

- **Perfis:** Mais FPS, Equilibrado, Mais qualidade e Sem otimização, todos editáveis. Gravam no driver NVIDIA o modo e o modelo do DLSS, V-Sync, limite de FPS, latência e energia, só para aquele jogo.
- **Otimizar para este PC:** você escolhe o FPS e o launcher muda a qualidade do próprio jogo (sombras, texturas, reflexos, resolução interna) até chegar lá. Por enquanto, em God of War e Batman: Arkham Knight.
- **Análise e cortes para PC fraco:** antes da primeira partida, o launcher olha o jogo e mostra o que dá para tirar da imagem, da profundidade de campo aos personagens de massinha.
- **Pré-carga:** lê parte do jogo do HD para a memória antes de abrir.
- **Shaders:** avisa quando um driver novo vai forçar a recompilação e pode tirar o limite do cache do driver.
- **Modo ultra desempenho:** energia no máximo, programas em segundo plano no modo econômico e, nos Dell G e Alienware, ventoinhas no modo mais forte (o mesmo da tecla G). Tudo volta ao que era quando o jogo fecha.
- **Overlay:** FPS, 1% mais lento, gráfico de quadros, placa, processador, memória e ventoinhas numa faixa fina. `Ctrl + Shift + O` mostra e esconde.

Também copia jogos para o SSD, levando os saves de volta ao HD quando a cópia é apagada.

## Ao fechar o jogo

O relatório da partida abre sozinho: FPS médio, 1% mais lento, travadas, temperaturas e memória livre, com um gráfico do começo ao fim e o que dá para melhorar. A ficha Partidas guarda as 30 últimas de cada jogo e compara os perfis. Conta só o tempo com o jogo na frente, e partidas com menos de um minuto ficam de fora.

## Otimizar para este PC

Fica em Ajustes > Imagem e vem desligado. São cinco níveis, de Mínimo a Máximo.

- O primeiro nível sai da memória da placa de vídeo. Depois, quem decide é a medição: se a partida ficou abaixo do FPS escolhido, a próxima abre um ou dois níveis abaixo; se sobrou desempenho, um acima. Partidas com menos de 2 minutos ou na bateria não contam.
- Com placa RTX usa DLSS. Nas outras, inclusive vídeo integrado, usa FSR.
- Só muda ajustes que o menu do jogo também muda, no arquivo do próprio jogo. Os originais ficam guardados e voltam quando você escolhe "Não mexer".
- Um jogo que exige mais do que o computador tem continua pesado até no nível Mínimo.

Medido no menu do God of War, em 1080p, no mesmo notebook:

| Placa | Nível | FPS |
|---|---|---|
| RTX 3050 6 GB | Alto | 79 |
| RTX 3050 6 GB | Mínimo | 113 |
| Vídeo integrado Intel UHD | Mínimo | 15 |

Em Batman: Arkham Knight, os ajustes foram conferidos só até a tela inicial. O ganho de FPS ainda não foi medido.

Para saber quanto o launcher ajuda, jogue o mesmo trecho com o perfil Sem otimização e depois com o seu. A ficha Partidas compara os dois.

## Análise e cortes para PC fraco

A análise abre sozinha quando você adiciona um jogo ou aperta Jogar num jogo novo. Depois, fica no botão Análise. São 17 cortes, em três grupos:

- **Quase não muda a imagem:** profundidade de campo, desfoque de movimento, brilho e efeitos de lente.
- **Muda um pouco:** suavização de bordas, sombra de contato, reflexos, névoa, sombras mais simples, partículas.
- **Muda muito:** sombras, luz indireta, grama e folhas, detalhes ao longe, texturas pixeladas, personagens de massinha, resolução 3D pela metade, tela em baixa resolução.

Dá para ligar um por um ou escolher um pronto: Sem perder imagem, PC fraco ou Massa de modelar. O launcher sugere um pela memória da placa de vídeo.

| Jogo | O que dá para tirar |
|---|---|
| God of War, Batman: Arkham Knight, Cities: Skylines II | O que o arquivo de ajustes do jogo permite |
| Outros em Unreal Engine 3 | O que o arquivo de ajustes do jogo permite |
| Unreal Engine 4 e 5 | Quase tudo, depois de abrir o jogo uma vez |
| Outros motores | Só a resolução da tela |
| Jogos com proteção contra trapaça | Só a resolução da tela: mudar os arquivos pode banir a conta |

- Os cortes valem para um jogo só. Escolher Nada devolve os ajustes originais.
- Um jogo em Unreal pode ignorar algum corte, porque cada estúdio muda o motor do seu jeito.
- A tela em baixa resolução só dura enquanto o jogo está aberto.
- Os cortes foram testados com jogos falsos e cópias de arquivos de ajustes reais. O visual e o ganho de FPS nos jogos de verdade ainda não foram medidos.

## Com o controle

O launcher inteiro funciona com o controle do Xbox. As dicas na tela mostram os botões nas cores do controle e mudam conforme o que dá para fazer ali.

| Botão | No launcher |
|---|---|
| A | Jogar, voltar ao jogo ou escolher |
| B | Voltar ou finalizar o jogo aberto (pergunta antes) |
| X | Ajustes |
| Y | Trocar de perfil |
| LB e RB | Passar jogos ou trocar de seção |
| Exibir | Entrar e sair do Big Picture (`F11` no teclado) |

| Atalho | Em qualquer programa, com o launcher aberto |
|---|---|
| Segurar Xbox por 5 s | Finaliza o jogo aberto, sem perguntar, e abre o launcher em Big Picture |
| Xbox + Menu | Alterna entre o jogo e o launcher |
| Xbox + Y | Mostra ou esconde as estatísticas |
| Xbox + X | Tira ou devolve o som |
| Xbox + direcional para cima ou para baixo | Volume |

- Finalizar um jogo perde o que não foi salvo nele.
- O controle vibra na hora de soltar. Sem fio, ele se desliga se você continuar segurando. Dá para trocar para 3 segundos em Ajustes > Controle.
- No Windows, o botão Xbox também abre a Game Bar. Se atrapalhar, desligue isso nos ajustes dela.
- Com o launcher fechado, só segurar o botão Xbox funciona, e só se você ligar isso em Ajustes > Controle > Com o launcher fechado.

## Bom saber

- Os ajustes de driver exigem placa NVIDIA. Sem ela, o resto funciona.
- Jogos de PC compilam os próprios shaders. Nenhum launcher faz isso por eles antes de abrir.
- FPS, temperatura do processador e ventoinhas exigem administrador. O instalador cria uma tarefa do Windows para isso, então ele não pergunta a cada jogo. Só um ajudante separado usa essa permissão; o launcher e os jogos rodam sem ela.
- O overlay não toca no jogo: conta os quadros pelos eventos do Windows. Em tela cheia exclusiva antiga ele pode não aparecer; use janela sem borda.
- O controle das ventoinhas usa a interface da própria Dell. Em outras marcas, o resto do modo ultra funciona e as ventoinhas ficam por conta do notebook.
- DLSS 5 é experimental. Fora das RTX 50, só age se o jogo tiver um mod de DLSS 5 instalado, e o FPS cai bastante.
- O jogo é aberto direto pelo `.exe`. Jogos online com anti-cheat podem exigir o programa próprio.
- Capas e fundos vêm da Steam, procurados pelo nome do jogo. Ao abrir, o launcher pergunta ao GitHub se há versão nova. Ele não envia mais nada pela internet, e o histórico das partidas fica só no seu PC.
- Quando há versão nova, um botão aparece no topo. O instalador baixado é comparado com o código de conferência que o GitHub publica antes de abrir, e o Windows pede permissão de administrador. A cópia portátil só abre a página do download.
- Sua lista e seus perfis ficam em `%LOCALAPPDATA%\MT Launcher` e continuam lá se você desinstalar.

## Compilar

Com o [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet run
dotnet run -- --selftest
```

Para usar como portátil, crie uma pasta `data` ao lado do `MTLauncher.exe`.
