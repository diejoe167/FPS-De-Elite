# FPS De Elite 🌿

**⬇️ [Baixar o FPS-De-Elite.exe](https://github.com/diejoe167/FPS-De-Elite/releases/latest/download/FPS-De-Elite.exe)** (Windows 10/11, sem instalar)

**por Noia De Elite** · diagnóstico e otimização de PC para jogos no Windows 10/11, com foco em Overwatch. É um `.exe` pequeno, sem instalação, que roda em qualquer Windows 10/11 (usa o .NET Framework 4.8, que já vem no sistema). O código e o arquivo se chamam `OtimizaPC`.

Ao abrir, aparece a **tela inicial**:

1. **🔍 Diagnóstico (só leitura):** lê RAM, paginação, discos, placa de vídeo, monitores, energia, ajustes de jogo do Windows, BIOS, jogos instalados e o Overwatch. Gera um relatório HTML na Área de Trabalho com o que mais vale a pena mexer, em ordem de impacto, e **como resolver** cada item.
2. **⚙️ Ajustes recomendados:** janela para escolher o que o programa muda sozinho. Antes de mexer, cria um ponto de restauração e guarda o valor antigo de cada item; **"Desfazer tudo"** volta exatamente ao que era.
3. **🎮 Modo Games:** antes de jogar. Liga o plano Alto desempenho com a CPU sem economia, dá prioridade ao jogo (agendamento, tarefa "Games", rede), desliga a gravação do Xbox, a aceleração do mouse e os atalhos de teclas de aderência, pausa o Windows Update, o SysMain e a telemetria, e baixa a prioridade do Explorer. **Não mexe** em Discord, clipes da NVIDIA, Spotify, antivírus, impressora ou download da Steam.
4. **↩️ Voltar do Modo Games:** volta cada item ao valor que tinha antes de ligar (backup em `%LOCALAPPDATA%\OtimizaPC\backup_modo_games.txt`).

5. **🌎 Servidor do Overwatch:** lista as regiões com o ping de cada uma; você marca onde quer jogar e as outras ficam bloqueadas no Firewall do Windows **só para o Overwatch.exe** (Battle.net e Steam). "Liberar todos" remove as regras. Mesmo princípio do [dropship](https://github.com/stowmyy/dropship), de onde vem a lista de IPs por região (`ips.json`); não use os dois juntos.
6. **📍 Registrador de quedas:** deixe aberto enquanto joga. Mede a cada segundo o roteador, a internet (1.1.1.1) e o servidor do Overwatch, conta as portas de rede de cada programa e vigia o aviso do Windows de "portas esgotadas" (eventos Tcpip 4231/4266). Caiu a partida? **Ctrl + Alt + M** (ou Q / Shift+F12, se o primeiro estiver ocupado) marca o momento e diz o provável culpado: casa, operadora, rota até a Blizzard, portas do PC ou servidor da Blizzard. Tudo fica em `%LOCALAPPDATA%\OtimizaPC\quedas\quedas_AAAA-MM-DD.txt`. Não precisa de administrador.
7. **📈 Medidor de engasgos:** grava cada quadro do jogo que está na tela, entre um aperto e outro do atalho (**Ctrl + Alt + G**, ou J / K / Shift+F9 se estiver ocupado), e junto o uso da placa, do processador, da tarefa mais pesada do jogo, da memória e do disco. No fim diz o FPS médio, a média do 1% e do 0,1% piores quadros, as travadas por minuto, **o que segura o FPS** (placa, processador, um limite ou o próprio jogo) e **com o que as travadas coincidem**. Dá para informar o FPS que você tinha antes, comparar duas medições e copiar um resumo para o grupo (sem nome do PC nem do usuário). Tudo fica em `%LOCALAPPDATA%\OtimizaPC\medicoes\` (`.txt`, `.json` e os quadros em `.csv`). Só lê: usa o rastreamento de eventos do Windows (ETW, eventos *Present* do DXGI/D3D9, a mesma fonte do PresentMon), sem abrir nem injetar nada no processo do jogo. Jogos em Vulkan ou OpenGL podem não aparecer.

**Atualização automática (a partir da 0.9.2):** ao abrir, o programa consulta a última versão publicada aqui no GitHub, baixa, confere o SHA-256 e troca o próprio .exe; se você ainda não clicou em nada, reabre já atualizado. Nenhum dado do PC é enviado. Sem internet ou sem permissão na pasta, continua na versão atual.

Os botões 2 a 5 e o 7 pedem permissão de administrador (UAC). Licença [MIT](LICENSE).

> ⚠️ O `.exe` não tem assinatura digital, então o Windows mostra "O Windows protegeu o computador". Clique em **Mais informações → Executar assim mesmo**. Se preferir, compile você mesmo (veja "Compilar").

## Fase 1: diagnóstico (só leitura)

| Área | O que olha | Por que importa |
|---|---|---|
| Memória RAM | quantidade, nº de pentes, velocidade de fábrica × velocidade real | 1 pente só = canal único (−10 a 30% FPS); XMP/EXPO desligado |
| Arquivo de paginação | automático/fixo, tamanho, limite e pico de memória confirmada | limite estourando = o Windows aumenta o arquivo no meio da partida (travada) |
| Discos | SSD NVMe / SSD / HD, espaço livre | Windows ou jogo em HD; C: quase cheio |
| Placa de vídeo | modelo, VRAM real (registro), idade do driver | driver velho; notebook com 2 GPUs |
| Monitores | Hz atual × máximo, placa em que o cabo está ligado | monitor de 144+ Hz rodando a 60; cabo na placa-mãe |
| Energia | plano, modo de energia, estado máximo do processador | CPU capada (ex.: 70%) |
| Ajustes do Windows | HAGS, otimizações para jogos em janela, Modo de Jogo, gravação do Xbox, caixinha de tela cheia | |
| Cache de shaders | tamanho do NVIDIA/AMD/D3D cache | cresce sem limite e ocupa o SSD |
| Inicialização / processos | o que abre com o Windows, overlays e programas pesados abertos | |
| Jogos | Steam, Epic, Battle.net, Riot, EA, Ubisoft e em que disco estão | jogo em HD |
| Overwatch | textura × VRAM, limite de FPS × Hz, Reflex, buffer triplo | |
| Energia (API `powrprof`) | valor EFETIVO de: estado mín./máx. da CPU, modo de turbo, núcleos estacionados, economia do PCIe, suspensão de USB | turbo desligado; PCIe em economia máxima |
| Placa ao vivo (`nvidia-smi`) | temperatura, uso, energia × limite, motivo de limitação, largura do PCIe | placa em x4/mal encaixada; power limit baixado; segurando por calor |
| Segurança × FPS | VBS / integridade de memória (Win32_DeviceGuard) | custa 5–10% em alguns jogos; decisão do usuário |
| Mouse/Discord/inicialização | aceleração do mouse, aceleração por hardware do Discord, inicialização rápida | |
| Rede | cabo × Wi-Fi, ping/oscilação/perda até o roteador e até 1.1.1.1 | Wi-Fi instável; perda de pacotes |
| BIOS | versão/data, UEFI × Legacy, Secure Boot, Resizable BAR (BAR1 do `nvidia-smi`), XMP permitido pelo chipset, virtualização — e se cada recurso EXISTE para aquela placa/CPU (regra por chipset/geração) | ReBAR desligado podendo ligar; Secure Boot faltando para Valorant/BF6/CoD |
| Undervolt | placa em carga batendo no limite de energia ou de temperatura (event reasons) | recomenda undervolt (Afterburner) só quando faz sentido |
| CPU antiga / placa-mãe | geração do processador pelo nome; modelo e chipset da placa-mãe | Intel ≤ 7ª geração / FX / Ryzen 1000 = gargalo; Windows 10 sem suporte |
| Placa por jogo | escolha de GPU por jogo (Configurações › Gráficos, `UserGpuPreferences`) | jogo em "Economia de energia" num PC com duas placas |
| Opções de desempenho | agendamento do processador, efeitos visuais (sysdm.cpl) | agendamento em "Serviços em segundo plano" |
| RAM cheia | RAM física ≥ 90% e quem mais usa | engasgo por paginação; fechar programas / 32 GB |
| **Comparação com o PC modelo** | ~43 configurações (energia, gráficos do Windows, efeitos visuais, paginação, mouse, Discord, Overwatch) lado a lado com as do PC modelo, embutidas no .exe pelo `Gerar EXE.bat` (`--exportar-referencia`) | o que está diferente + como mudar |
| **Uso agora** | barras: CPU (e quem usa), RAM, memória confirmada, GPU, VRAM, temperatura, energia, disco | rodar com o jogo aberto mostra o quanto ele exige |

Bibliotecas avaliadas (12-11): o LibreHardwareMonitor **não** é usado porque o driver WinRing0 é acusado pelo Defender. O PresentMon não é embutido: o Medidor de engasgos lê os mesmos eventos direto do Windows (conferido contra o PresentMon 2.3.1). O NvAPIWrapper para a fase 2 e o AMD ADLX para quando algum amigo tiver placa AMD.

Itens que o programa **não** coloca, de propósito (placebo ou risco no PC dos outros): desligar SmartScreen ou Windows Update, ajustes de rede TCP, `disabledynamictick`, matar processos à força.

## Fase 2: ajustes com desfazer (v0.6.0)

O botão **Ajustes recomendados** abre o programa de novo como administrador (UAC), na janela **"Ajustes recomendados"** (`--ajustes`): uma lista com caixas de marcar, mostrando "Agora → Vai ficar" e a explicação de cada item.

- **Aplicar selecionados** cria um ponto de restauração do Windows. Antes de cada item, guarda o valor antigo em `%LOCALAPPDATA%\OtimizaPC\backup_ajustes.txt`; só guarda a 1ª vez, então o desfazer volta ao original. Depois aplica e confere se mudou.
- **Desfazer tudo** volta cada item, do último para o primeiro, e apaga o backup.
- Vêm marcados só os ajustes seguros. Os que mudam o jeito de usar o PC (inicialização, paginação, captura do Xbox, efeitos visuais, USB) ficam para a pessoa marcar.

| Grupo | Ajustes |
|---|---|
| Energia | plano Alto desempenho (cria a partir do modelo do Windows se estiver escondido), estado mínimo da CPU 100%, PCIe sem economia, suspensão de USB |
| Windows e jogos | Modo de Jogo, gravação em segundo plano do Xbox, captura do Xbox, agendamento "Programas (38)", otimizações para jogos em janela (Win11), efeitos visuais como os do PC modelo |
| Memória | paginação fixa 16 GB (só com RAM ≤ 16 GB e ≥ 20 GB livres; vale depois de reiniciar) |
| Monitor | Hz máximo na resolução atual, por monitor |
| Mouse | desligar a aceleração |
| Overwatch e jogos | placa "Alto desempenho" por jogo (só com duas placas), "desabilitar otimizações de tela cheia" (só em tela cheia), textura Ultra/Épica → Alta (com VRAM ≤ 8 GB e o jogo fechado) |
| Rede | desligar a economia de energia da placa com cabo (Energia Eficiente Ethernet, Ethernet Verde, Gigabit Lite, Advanced EEE, Power Saving Mode, suspensão seletiva USB — a internet pisca ~5 s ao aplicar); dobrar a faixa de portas dinâmicas 16 mil → 32 mil (só se o Windows avisou que esgotaram nos últimos 30 dias) |
| Segurança × FPS | desligar a integridade de memória / VBS (5–10% de FPS com a CPU no gargalo). Nunca vem marcado, pede confirmação com aviso ao ligar, vale depois de reiniciar; não aparece se estiver travado por UEFI ou política |
| Limpeza | apagar o cache de shaders (> 10 GB; sem desfazer, ele se refaz) |
| Inicialização | não abrir cada programa com o Windows (igual ao Gerenciador de Tarefas; antivírus e drivers de áudio/vídeo ficam fora) |

Linha de comando, para testar: `--ajustes --listar`, `--ajustes --aplicar id1,id2`, `--ajustes --desfazer`, Com `--sem-admin` não pede UAC, e os itens de administrador falham.

## Compilar

Precisa do .NET SDK 8 (o alvo é o .NET Framework 4.8, que já vem no Windows 10/11, então o .exe tem ~80 KB e não exige instalar nada).

```
Gerar EXE.bat
```

Gera `dist\OtimizaPC.exe` (e copia também para `C:\dev\_saidas\OtimizaPC\` se essa pasta existir). Linha de comando (sem tela, para testes): `--servidores --listar`, `--registrador`, `--medidor` (ou `--medidor --segundos N --pid P --saida arq`, sem tela, como administrador), `--atualizar`, `--saida <pasta>`, `--sem-abrir`, `--modo-games --sem-tela`, `--volta-modo-games --sem-tela`.

O script também roda `--exportar-referencia` e embute as configurações do PC onde ele foi compilado no `.exe` (`src\referencia.txt`, fora do Git). É isso que alimenta a seção "Comparação com o PC modelo": compile no PC que você quer usar de modelo. Sem esse arquivo, a seção simplesmente não aparece.

Como o .exe não tem assinatura digital, o Windows mostra "O Windows protegeu o computador". Para rodar, clique em **Mais informações → Executar assim mesmo**.
