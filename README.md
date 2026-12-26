<img src="ui/icon.svg" width="96" alt="">

# MT Launcher

Launcher de jogos para Windows que prepara o PC antes de abrir cada jogo. Feito para quem guarda os jogos num HD externo.

**[Baixar o instalador](https://github.com/matheusps98/mt-launcher/releases/latest/download/MT-Launcher-Setup.exe)** (Windows 10 ou 11, 64 bits)

O instalador não tem assinatura digital, então o Windows pode mostrar "O Windows protegeu o computador". Ele é compilado pelo próprio GitHub a partir deste código: veja em [Actions](https://github.com/matheusps98/mt-launcher/actions).

## O que ele faz ao apertar Jogar

- **Perfis:** Mais FPS, Equilibrado, Mais qualidade, Silencioso (ventoinhas no automático e até 60 FPS) e Sem otimização, todos editáveis. Gravam no driver NVIDIA o modo e o modelo do DLSS, V-Sync, limite de FPS, latência e energia, só para aquele jogo.
- **Otimizar para este PC:** você escolhe o FPS e o launcher muda a qualidade do próprio jogo (sombras, texturas, reflexos, resolução interna) até chegar lá. Por enquanto, em God of War, Batman: Arkham Knight e Cyberpunk 2077.
- **Análise e cortes para PC fraco:** antes da primeira partida, o launcher olha o jogo e mostra o que dá para tirar da imagem, da profundidade de campo aos personagens de massinha.
- **Pré-carga:** aprende quais arquivos o jogo usa para abrir e, da segunda vez em diante, lê esses arquivos do HD na frente dele, sem fazer você esperar. O ganho é pequeno: num HD USB, com nada na memória, o God of War chegou ao menu em 70 e 71 s, contra 74, 75 e 76 s sem ela. No Batman, mesmo com tudo já na memória, o ganho não passou de 4 s.
- **Conferência antecipada:** alguns jogos passam por milhares de arquivos ao abrir, e o antivírus do Windows confere cada um. Num HD isso vira uma parada longa. Com o jogo escolhido na tela, o launcher já vai abrindo esses arquivos, para o antivírus terminar antes. Os números estão mais abaixo.
- **Shaders:** avisa quando um driver novo vai forçar a recompilação, pode tirar o limite do cache do driver e, em jogos Unreal 4 e 5, pede que os shaders sejam criados no carregamento.
- **Modo ultra desempenho:** energia no máximo, programas em segundo plano no modo econômico, memória devolvida por eles quando sobra pouca e, nos Dell G e Alienware, ventoinhas no modo mais forte (o mesmo da tecla G). Tudo volta ao que era quando o jogo fecha.
- **Fechar programas ao jogar:** em Ajustes > Desempenho, você marca os programas que devem fechar quando um jogo abre. Eles voltam quando o jogo fecha. Se um deles perguntar se quer salvar, fica aberto. Programas que estão só ao lado do relógio não entram: no modo ultra, eles já devolvem a memória que não estão usando. Se o launcher cair no meio do jogo, eles não voltam sozinhos.
- **Overlay:** FPS, 1% mais lento, gráfico de quadros, placa, processador, memória e ventoinhas numa faixa fina. `Ctrl + Shift + O` mostra e esconde. O nome em azul é quem está segurando o FPS. Sem placa NVIDIA, da placa aparece só o uso.
- **Avisos durante o jogo:** uma vez por partida, quando sobra menos de 0,5 GB de memória, quando a placa ou o processador esquentam demais e quando o notebook sai da tomada. A temperatura da placa só é lida em NVIDIA, e a do processador precisa da permissão de administrador.
- **Fora da tomada:** em Perfis, dá para escolher um perfil que entra sozinho quando o notebook está na bateria.

Com menos de 6 GB de memória livre, a tela mostra quais programas mais ocupam espaço e oferece fechá-los pela janela deles. Se houver algo por salvar, o programa pergunta.

Jogos da Paradox, como Cities: Skylines II, podem abrir direto, sem o programa da loja: jogos novos já entram assim, e nos que estão na lista o botão fica em Este jogo > Abrir o jogo direto. Só testei com o Cities, e uma cópia da Steam pode pedir para abrir por ela.

Jogos novos entram sozinhos na lista. O launcher guarda a pasta onde seus jogos ficam e procura subpastas novas nela ao abrir, ao voltar para a janela e quando o HD é conectado. O botão Atualizar lista, no topo, faz isso na hora. Um jogo que ainda está sendo copiado, baixado ou extraído só entra ao terminar, e um que você tirou da lista só volta por Adicionar jogos.

Jogos instalados pela Steam e pela Epic são achados à parte: o botão Adicionar jogos mostra quais são e pergunta se você quer colocar na lista. Eles abrem pela própria loja, então não têm cópia para o SSD. Isso só foi testado com lojas falsas, montadas para o teste.

Os favoritos ficam na frente, seguidos dos jogos abertos há menos tempo.

Em Este jogo > Opções de abertura, dá para passar texto ao jogo, como -dx11. Jogos da Steam e da Epic não têm esse campo aqui: use o da loja.

Também copia jogos para o SSD, levando os saves de volta ao HD quando a cópia é apagada.

Se o jogo inteiro não cabe, dá para copiar só 4, 8, 16 ou 32 GB, em Este jogo > SSD. Vão os programas do jogo, os arquivos que ele leu ao abrir da última vez e os lidos há menos tempo. O resto continua no HD, ligado por atalhos do Windows (links simbólicos), então o HD precisa estar conectado para jogar. O Windows pede permissão de administrador uma vez por cópia, para criar esses atalhos.

A Pré-carga na memória, em Desempenho, é outra coisa: ela lê do HD para a memória enquanto o jogo abre, até metade da memória livre, e não ocupa espaço no SSD.

## Jogos em nuvem

Ao lado de Adicionar jogos fica Jogos em nuvem, por enquanto com o Xbox Cloud Gaming. A página do Xbox abre dentro do próprio launcher, em tela cheia, e dá para usar com o controle.

- Um toque no botão Xbox vai ao launcher e volta ao jogo, sem recarregar. Segurar fecha. Sem controle, F11 volta ao launcher e Alt + F4 fecha só o jogo em nuvem.
- Na primeira vez, o aviso de cookies e o login da Microsoft podem precisar de teclado e mouse. Se o Windows usa uma conta da Microsoft, o login pode entrar sozinho com ela.
- O login fica guardado neste PC, num perfil só dessa página. O launcher não vê a sua senha, e a página não tem acesso ao que o launcher faz no PC.
- Os perfis, o overlay e os cortes não valem aqui: o jogo roda nos servidores da Microsoft, e o que conta é a sua internet.

Foi testado até a página inicial do Xbox, com um controle simulado e sem entrar em nenhuma conta. Uma partida em nuvem ainda não foi testada.

## Ao fechar o jogo

O relatório da partida abre sozinho: FPS médio, 1% mais lento, travadas, temperaturas e memória livre, com um gráfico do começo ao fim e o que dá para melhorar. A ficha Partidas guarda as 30 últimas de cada jogo e compara os perfis. Conta só o tempo com o jogo na frente, e partidas com menos de um minuto ficam de fora.

Também diz quem segurou o FPS: a placa de vídeo, o processador, o limite escolhido ou algo fora da placa. Vale para placas NVIDIA, Intel e AMD; o contador usado nas duas últimas foi conferido numa Intel UHD, e em AMD não foi testado. O tempo total de cada jogo é somado a cada partida.

## Cópia dos saves

Ao fechar o jogo, o launcher guarda uma cópia dos saves no próprio PC, para o caso de o HD falhar ou um save estragar. Ficam as 5 últimas de cada jogo, em Este jogo > Saves, com um botão para voltar a qualquer uma. Os saves do momento viram uma cópia antes, para dar para desfazer, e a troca só acontece se a cópia estiver inteira.

- São procurados na pasta do jogo e nas pastas do usuário com o nome dele (Documentos, Jogos Salvos e AppData). Se o jogo guarda em uma pasta com outro nome, o launcher não acha e avisa quando você aperta Copiar agora.
- Saves que somam mais de 1 GB não são copiados.
- Tirar o jogo da lista não apaga as cópias. Elas ficam em `%LOCALAPPDATA%\MT Launcher\saves`.
- Dá para guardar uma segunda cópia em outra pasta, como a do Google Drive. Num PC novo, ao escolher a mesma pasta, as cópias voltam para a lista dos jogos com o mesmo nome.

## HD externo

- Se o HD estiver em repouso ou parar de responder, o launcher abre em 2 segundos mesmo assim, avisa qual disco é, libera os outros jogos e se completa sozinho quando ele responde.
- Ao abrir, avisa se o Windows anotou falhas de disco nas últimas 24 horas.
- Em Este jogo > Disco, mede a velocidade de leitura (3 segundos, um pedaço por vez) e conta as falhas dos últimos 30 dias. O Windows não diz qual disco falhou.
- Se o HD voltar com outra letra (E: virou F:, por exemplo), o launcher reconhece o mesmo disco e continua abrindo os jogos, com perfis, cortes e cópias de saves.
- A conferência antecipada abre 4 arquivos por vez e para sozinha se o HD ficar 3 segundos sem andar.
- Jogos com mais de 16 mil arquivos, como o God of War, ficam de fora dela: o antivírus esqueceria os primeiros antes do fim.

Quanto o Batman: Arkham Knight (6.378 arquivos) ficou parado ao abrir, num HD USB de 5.400 rpm, depois de o antivírus já ter esquecido os arquivos dele:

| Como foi aberto | Segundos parado |
|---|---|
| Sem o launcher | 42, 51 e 60 |
| Jogar apertado logo que o launcher abriu | 48 |
| Jogar apertado depois de 30 s com o jogo na tela | 10, 12 e 16 |

Ou seja, só ajuda se o jogo ficar um pouco na tela antes. Quando o antivírus ainda lembra dos arquivos, o jogo já abre rápido (5 a 6 s) com ou sem o launcher.

## Otimizar para este PC

Fica em Ajustes > Imagem e vem desligado. São cinco níveis, de Mínimo a Máximo.

- O primeiro nível sai da memória da placa de vídeo. Depois, quem decide é a medição: se a partida ficou abaixo do FPS escolhido, a próxima abre um ou dois níveis abaixo; se sobrou desempenho, um acima. Partidas com menos de 2 minutos ou na bateria não contam.
- No God of War, com placa RTX usa DLSS; nas outras, inclusive vídeo integrado, usa FSR. No Cyberpunk também, e o ray tracing fica desligado em todos os níveis; nele, só a gravação dos ajustes foi testada, sem abrir o jogo para medir. O Batman não tem nenhum dos dois, então o nível Mínimo baixa a resolução da tela enquanto ele está aberto.
- Só muda ajustes que o menu do jogo também muda, no arquivo do próprio jogo. Os originais ficam guardados e voltam quando você escolhe "Não mexer".
- Um jogo que exige mais do que o computador tem continua pesado até no nível Mínimo.

Medido no menu do God of War, em 1080p, no mesmo notebook:

| Placa | Nível | FPS |
|---|---|---|
| RTX 3050 6 GB | Alto | 79 |
| RTX 3050 6 GB | Mínimo | 113 |
| Vídeo integrado Intel UHD | Mínimo | 15 |

Para saber quanto o launcher ajuda, jogue o mesmo trecho com o perfil Sem otimização e depois com o seu. A ficha Partidas compara os dois.

## Análise e cortes para PC fraco

A análise abre sozinha quando você adiciona um jogo ou aperta Jogar num jogo novo. Depois, fica no botão Análise. São 18 cortes, em três grupos:

- **Quase não muda a imagem:** profundidade de campo, desfoque de movimento, brilho e efeitos de lente.
- **Muda um pouco:** suavização de bordas, sombra de contato, reflexos, névoa, sombras mais simples, texturas mais leves, partículas.
- **Muda muito:** sombras, luz indireta, grama e folhas, detalhes ao longe, texturas pixeladas, personagens de massinha, resolução 3D pela metade, tela em baixa resolução.

Dá para ligar um por um ou escolher um pronto: Sem perder imagem, PC fraco ou Massa de modelar. Os dois últimos também baixam a resolução. O launcher sugere um pela memória da placa de vídeo.

Medido com o teste de desempenho do próprio Batman: Arkham Knight, no vídeo integrado Intel UHD de um i7-13650HX:

| Cortes | Tela | FPS mínimo | FPS médio |
|---|---|---|---|
| Nenhum | 1080p | 8 | 12 |
| Sem perder imagem | 1080p | 9 | 14 |
| Nenhum | 720p | 15 | 21 |
| PC fraco | 720p | 20 | 29 |
| Massa de modelar | 720p | 23 | 31 |

Uma medição de cada. Texturas mais leves também baixam a memória usada pelo jogo, de 8 para 6 GB. Numa RTX 3050, onde o jogo já passa de 100 FPS, Sem perder imagem rendeu só 5% a mais.

No menu do God of War, com o mesmo vídeo integrado e as texturas e efeitos que já estavam no jogo:

| Cortes | Tela | FPS |
|---|---|---|
| Nenhum | 1080p | 6 |
| PC fraco | 720p | 12 |
| Massa de modelar | 720p | 21 |

O God of War triplica, mas continua lento demais para jogar nesse vídeo. O launcher não faz um jogo pesado rodar bem em qualquer computador.

| Jogo | O que dá para tirar |
|---|---|
| God of War, Batman: Arkham Knight, Cities: Skylines II, Cyberpunk 2077 | O que o arquivo de ajustes do jogo permite |
| Outros em Unreal Engine 3 | O que o arquivo de ajustes do jogo permite |
| Unreal Engine 4 e 5 | Quase tudo, depois de abrir o jogo uma vez |
| Outros motores | Só a resolução da tela |
| Jogos com proteção contra trapaça | Só a resolução da tela: mudar os arquivos pode banir a conta |

- Os cortes valem para um jogo só. Escolher Nada devolve os ajustes originais.
- Um jogo em Unreal pode ignorar algum corte, porque cada estúdio muda o motor do seu jeito.
- A tela em baixa resolução só dura enquanto o jogo está aberto.
- Em Unreal Engine 4 e 5, os cortes e o preparo dos shaders foram testados só na gravação dos arquivos. Nenhum jogo desses foi aberto para medir.

## Com o controle

O launcher inteiro funciona com o controle do Xbox. As dicas na tela mostram os botões nas cores do controle e mudam conforme o que dá para fazer ali. Para escrever um nome, aperte A no campo e use o teclado da tela. Para apontar uma pasta ou um executável, o launcher mostra a lista dele no lugar da janela do Windows. O analógico direito rola os ajustes.

Para ligar um controle sem fio, abra Ajustes > Controle e escolha Procurar controles. Com o controle em modo de parear, ele aparece na lista e conecta com um clique, seja o do Xbox ou um genérico. É preciso ter Bluetooth no PC; sem ele, veja [Usar o controle pelo celular](#usar-o-controle-pelo-celular).

- Controles no modo Xbox (X-input) funcionam em tudo: no launcher, nos atalhos e nos jogos.
- Genéricos em outro modo funcionam no launcher. O botão Xbox e muitos jogos não respondem a eles; vários têm um modo X-input, descrito no manual.
- A procura foi testada com um controle de verdade. Conectar um controle novo e usar um genérico foram testados só com controles simulados.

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
| Tocar no Xbox, ou Xbox + Menu | Alterna entre o jogo e o launcher |
| Xbox + Y | Mostra ou esconde as estatísticas |
| Xbox + X | Tira ou devolve o som |
| Xbox + direcional para cima ou para baixo | Volume |

- Finalizar um jogo perde o que não foi salvo nele. O launcher espera até 30 segundos se o jogo estiver ocupado fechando, para não cortar os ajustes pela metade; se ele não atender ou já estiver travado, encerra em 8.
- O controle vibra na hora de soltar. Sem fio, ele se desliga se você continuar segurando. Dá para trocar para 3 segundos, ou desligar o toque e o segurar, em Ajustes > Controle.
- A carga da bateria aparece na ficha Controle, em quatro níveis (o Windows não informa a porcentagem), com aviso quando fica baixa, inclusive durante o jogo.
- No Windows, o botão Xbox também abre a Game Bar. Se atrapalhar, desligue isso nos ajustes dela.
- Com o launcher fechado, só segurar o botão Xbox funciona, e só se você ligar isso em Ajustes > Controle > Com o launcher fechado.

## Usar o controle pelo celular

Serve para o PC sem Bluetooth: o controle fica ligado ao celular Android, por Bluetooth ou cabo, e os comandos chegam ao PC pela rede da casa. Para os jogos, é um controle Xbox comum.

**[Baixar o aplicativo para Android](https://github.com/matheusps98/mt-launcher/releases/latest/download/MT-Launcher.apk)** (Android 8 ou mais novo)

1. No PC, abra Ajustes > Controle e escolha Mostrar o código.
2. No celular, na mesma rede, abra o MT Launcher, digite o código e toque em Conectar.
3. Ligue o controle no celular. O desenho na tela acompanha os botões.

Das próximas vezes, basta abrir os dois: o celular volta sozinho, sem código.

- O celular segue conectado ao PC com a tela bloqueada ou com outro aplicativo na frente. Uma notificação fixa mostra a conexão e tem o botão Encerrar. Os botões do controle chegam com o MT Launcher na tela, mesmo bloqueada; com outro aplicativo na frente, só na versão completa.
- Na primeira vez, o aplicativo pede para mostrar a notificação e para sair da economia de bateria. No Samsung, abre também a lista de aplicativos que nunca são suspensos: toque em + e marque MT Launcher.
- A versão completa, [MT-Launcher-completo.apk](https://github.com/matheusps98/mt-launcher/releases/latest/download/MT-Launcher-completo.apk), usa o controle também com outro aplicativo na frente. Para isso ela traz um serviço de acessibilidade, porque o Android só entrega os botões à tela aberta ou a um serviço desses. O Google Play Protect [bloqueia](https://developers.google.com/android/play-protect/warning-dev-guidance) aplicativos com esse serviço baixados pelo navegador, então instale pelo cabo, com a depuração USB ligada: `adb install -r MT-Launcher-completo.apk`. Depois, ligue o MT Launcher em Acessibilidade. O serviço lê só o controle, e só com um PC conectado. Os analógicos fora do aplicativo exigem o Android 14. Se o Android disser que a configuração é restrita, abra as informações do aplicativo, toque nos três pontos e em Permitir configurações restritas.
- Com a tela apagada pelo botão do celular, o Android não entrega os botões: o primeiro acende a tela e os seguintes já valem. Para jogar com a tela apagada, deixe o aplicativo aberto e vire o celular para baixo.
- Mouse e teclado, no aplicativo, abre um touchpad e um campo que digita direto no PC, útil para entrar em contas sem levantar. Vale para o Windows todo, menos a tela de senha do Windows e os programas abertos como administrador.
- O launcher também precisa estar aberto no PC. A vibração do jogo volta para o controle, se o celular souber fazê-lo vibrar.
- O código vale por 3 minutos e 5 tentativas. Dele sai uma chave que só os dois aparelhos têm: ela assina cada comando e criptografa o que você digita. O aplicativo não vê a tela nem os arquivos do PC, mas quem estiver com o celular conectado pode usar o mouse e o teclado. Para tirar um celular, escolha Esquecer em Ajustes > Controle.
- O controle virtual usa o driver [ViGEmBus](https://github.com/nefarius/ViGEmBus), da Nefarius, que o instalador do MT Launcher já traz. O projeto dele foi encerrado em 2023, mas a última versão é assinada e funciona no Windows 10 e 11. Desinstalar o MT Launcher não tira o driver, porque outros programas podem usá-lo: para tirar, procure ViGEm Bus Driver nos aplicativos do Windows.
- O controle e a conexão por código foram testados com um celular de verdade. O uso fora do aplicativo, o mouse e o teclado, só com um celular simulado.

## Bom saber

- Os ajustes de driver (DLSS, V-Sync, limite de FPS, filtros, energia da placa e latência) exigem placa NVIDIA. Sem ela, aparecem bloqueados e o resto funciona. Isso foi testado simulando a falta da placa, não num PC sem ela.
- Jogos de PC compilam os próprios shaders. Nenhum launcher faz isso por eles antes de abrir. O que dá para fazer, em Unreal 4 e 5, é pedir que o jogo crie os shaders no carregamento em vez de no meio da partida: Ajustes > Desempenho > Preparar shaders. Vem desligado, porque gasta mais memória e o carregamento demora mais.
- FPS, temperatura do processador e ventoinhas exigem administrador. O instalador cria uma tarefa do Windows para isso, então ele não pergunta a cada jogo. Só um ajudante separado usa essa permissão; o launcher e os jogos rodam sem ela.
- Com o jogo aberto, a tela do launcher dorme: de 413 MB de memória, ele fica com menos de 100 MB em uso. Voltar a ele acorda a tela.
- O overlay não toca no jogo: conta os quadros pelos eventos do Windows. Em tela cheia exclusiva antiga ele pode não aparecer; use janela sem borda.
- O controle das ventoinhas usa a interface da própria Dell. Em outras marcas, o resto do modo ultra funciona e as ventoinhas ficam por conta do notebook.
- DLSS 5 é experimental. Fora das RTX 50, só age se o jogo tiver um mod de DLSS 5 instalado, e o FPS cai bastante.
- O jogo é aberto direto pelo `.exe`. Jogos online com anti-cheat podem exigir o programa próprio.
- Capas e fundos vêm da Steam, procurados pelo nome do jogo. Sem nenhum jogo na lista, as capas que enfeitam a tela também vêm de lá. Ao abrir, o launcher pergunta ao GitHub se há versão nova. Ele não envia mais nada pela internet, e o histórico das partidas fica só no seu PC.
- Quando há versão nova, um botão aparece no topo. O instalador baixado é comparado com o código de conferência que o GitHub publica antes de abrir, e o Windows pede permissão de administrador. A cópia portátil só abre a página do download.
- Sua lista e seus perfis ficam em `%LOCALAPPDATA%\MT Launcher` e continuam lá se você desinstalar.

## Compilar

Com o [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet run
dotnet run -- --selftest
```

O aplicativo do celular sai de `android/build.ps1`, que usa só o SDK do Android e o JDK. Na primeira vez ele cria uma chave de assinatura em `~/.mt-launcher`; guarde uma cópia, porque o Android só atualiza o aplicativo assinado com a mesma chave.

Para usar como portátil, crie uma pasta `data` ao lado do `MTLauncher.exe`.
