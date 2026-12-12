using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OtimizaPC
{
    /// <summary>Etapas que leem o Windows: energia, ajustes de jogo, cache, inicialização, processos, jogos.</summary>
    static partial class Checks
    {
        // ------------------------------------------------------------------ Energia
        public static void Energia(Contexto c)
        {
            const string area = "Energia";
            const string raiz = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
            string ativo = (Reg.Str(HKLM, raiz, "ActivePowerScheme") ?? "").ToLowerInvariant();
            var nomes = new Dictionary<string, string>
            {
                ["381b4222-f694-41f0-9685-ff5bb260df2e"] = "Equilibrado",
                ["8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"] = "Alto desempenho",
                ["a1841308-3541-4fab-bc81-f71556f20b4a"] = "Economia de energia",
                ["e9a42b02-d5df-448d-aa00-03f14749eb61"] = "Desempenho máximo",
            };
            string nome;
            if (!nomes.TryGetValue(ativo, out nome))
            {
                string fn = Reg.Str(HKLM, $@"{raiz}\{ativo}", "FriendlyName") ?? "";
                nome = fn.StartsWith("@") || fn.Length == 0 ? "personalizado" : $"personalizado ({fn.Split(',').Last()})";
            }

            string overlay = (Reg.Str(HKLM, raiz, "ActiveOverlayAcPowerScheme") ?? "").ToLowerInvariant();
            string modo = overlay == "ded574b5-45a0-4f42-8737-46345c09c238" ? "Melhor desempenho"
                        : overlay == "961cc777-2547-4f9d-8174-7d86181b8a7a" ? "Melhor eficiência energética"
                        : "Equilibrado";
            c.Fato("Energia", $"plano {nome}; modo de energia (na tomada): {modo}");

            if (ativo == "a1841308-3541-4fab-bc81-f71556f20b4a")
                c.Add(area, Nivel.Problema, Impacto.Alto, "Plano de energia em \"Economia de energia\"",
                    "Nesse plano a CPU fica segurada para gastar menos — o jogo perde FPS.",
                    "Painel de Controle → Opções de Energia → escolher \"Equilibrado\" ou \"Alto desempenho\".");
            else if (modo == "Melhor eficiência energética")
                c.Add(area, Nivel.Atencao, Impacto.Medio, "Modo de energia em \"Melhor eficiência energética\"",
                    "O Windows segura a CPU para economizar.",
                    "Configurações → Sistema → Energia (e bateria) → Modo de energia → \"Melhor desempenho\".");

            // Valores EFETIVOS do plano pela API de energia (o registro só guarda o que foi alterado)
            var plano = Native.PlanoAtivo();
            if (plano == null) return;
            var g = plano.Value;
            const string PROC = "54533251-82be-4824-96c1-47b60b740d00";
            const string caminhoAvancado = "Painel de Controle → Opções de Energia → Alterar configurações do plano → Alterar configurações de energia avançadas → ";
            uint? max = Native.Energia(g, PROC, "bc5038f7-23e0-4960-96da-33abaf5935ec");
            uint? min = Native.Energia(g, PROC, "893dee8e-2bef-41e0-89c6-b55d0929964c");
            uint? turbo = Native.Energia(g, PROC, "be337238-0d82-4146-a960-4f3749d470c7");
            uint? nucleos = Native.Energia(g, PROC, "0cc5b647-c1df-4637-891a-dec35c318583");
            uint? pcie = Native.Energia(g, "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5");
            uint? usb = Native.Energia(g, "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
            uint? maxBat = Native.Energia(g, PROC, "bc5038f7-23e0-4960-96da-33abaf5935ec", tomada: false);

            string[] turboNome = { "desligado", "ligado", "agressivo", "eficiente", "eficiente agressivo", "agressivo garantido", "eficiente agressivo garantido" };
            var tab = new List<string[]> { new[] { "Configuração (na tomada)", "Valor", "Melhor para jogo" } };
            if (max != null) tab.Add(new[] { "Estado máximo do processador", $"{max}%", "100%" });
            if (min != null) tab.Add(new[] { "Estado mínimo do processador", $"{min}%", "5% já serve (100% só gasta mais energia)" });
            if (turbo != null) tab.Add(new[] { "Modo de turbo da CPU", turbo < turboNome.Length ? turboNome[turbo.Value] : turbo.ToString(), "ligado ou agressivo" });
            if (nucleos != null) tab.Add(new[] { "Núcleos sempre acordados (anti-estacionamento)", $"{nucleos}%", "100% em desktop (efeito pequeno nas CPUs atuais)" });
            if (pcie != null) tab.Add(new[] { "Economia de energia do PCIe", pcie == 0 ? "desligada" : pcie == 1 ? "moderada" : "máxima", "desligada" });
            if (usb != null) tab.Add(new[] { "Suspensão seletiva de USB", usb == 0 ? "desligada" : "ligada", "desligada (se o mouse/headset dá micro-travadas)" });
            c.Add(area, Nivel.Info, Impacto.Nenhum, $"Configurações do plano \"{nome}\"").Tabela = tab;

            if (max != null && max < 100)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"CPU limitada a {max}% mesmo na tomada",
                    "O \"estado máximo do processador\" está abaixo de 100%: a CPU nunca chega no turbo. Em notebook isso às vezes vem de fábrica ou de app de \"economia\".",
                    caminhoAvancado + "Gerenciamento de energia do processador → Estado máximo do processador → Na tomada: 100%.");
            else if (max != null)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "CPU liberada até 100% na tomada");

            if (turbo == 0)
                c.Add(area, Nivel.Problema, Impacto.Alto, "Turbo da CPU DESLIGADO",
                    "Com o turbo desligado a CPU fica presa na frequência base (às vezes metade da máxima). Em jogo isso é muito FPS perdido.",
                    "Esta opção costuma estar escondida. No PowerShell como administrador: powercfg -attributes SUB_PROCESSOR PERFBOOSTMODE -ATTRIB_HIDE e depois " +
                    caminhoAvancado + "Gerenciamento de energia do processador → Modo de aumento de desempenho do processador → Agressivo.");
            else if (turbo != null)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Turbo da CPU {turboNome[Math.Min(turbo.Value, (uint)turboNome.Length - 1)]}");

            if (!c.Notebook && pcie == 2)
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "Economia de energia do PCIe no máximo",
                    "A placa de vídeo e o SSD NVMe podem demorar a \"acordar\" e dar pequenos engasgos.",
                    caminhoAvancado + "PCI Express → Gerenciamento de energia do estado de link → Desativado.");
            if (usb == 1)
                c.Add(area, Nivel.Info, Impacto.Baixo, "Suspensão seletiva de USB ligada",
                    "Normal. Só vale desligar se o mouse ou o headset tiverem micro-travadas ou desconectarem sozinhos.",
                    caminhoAvancado + "Configurações de USB → Configuração de suspensão seletiva de USB → Desabilitado.");
            if (c.Notebook && maxBat != null && maxBat < 100)
                c.Add(area, Nivel.Info, Impacto.Nenhum, $"Na bateria a CPU vai até {maxBat}%", "Normal para economizar bateria — mais um motivo para jogar na tomada.");
        }

        // ------------------------------------------------------------------ Ajustes de jogo do Windows
        public static void AjustesWindows(Contexto c)
        {
            const string area = "Ajustes de jogo do Windows";

            int? hags = Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            string hs = hags == 2 ? "ligado" : hags == 1 ? "desligado" : "no padrão do Windows";
            if (hags == 1 && Regex.IsMatch(c.GpuNome ?? "", @"RTX\s*(40|50)\d\d", RegexOptions.IgnoreCase))
                c.Add(area, Nivel.Atencao, Impacto.Medio, "HAGS desligado numa RTX 40/50",
                    "O Frame Generation (DLSS 3/4) só funciona com o HAGS ligado.",
                    "Configurações → Sistema → Tela → Gráficos → Alterar configurações gráficas padrão → ligar \"Agendamento de GPU acelerado por hardware\" → reiniciar.");
            else
                c.Add(area, Nivel.Info, Impacto.Nenhum, $"HAGS (agendamento de GPU acelerado por hardware): {hs}",
                    "Muda pouco o FPS para um lado ou para o outro. Só é obrigatório para o Frame Generation das RTX 40/50.");

            string dx = Reg.Str(HKCU, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") ?? "";
            int.TryParse(Reg.Str(HKLM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild"), out int build);
            if (build > 0 && build < 22000) { } // a opção só existe no Windows 11
            else if (dx.Contains("SwapEffectUpgradeEnable=1"))
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Otimizações para jogos em janela: ligadas");
            else
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "Otimizações para jogos em janela: não ligadas",
                    "Para quem joga em \"tela cheia em janela\"/sem bordas: reduz o atraso e libera G-Sync/FreeSync nesse modo.",
                    "Configurações → Sistema → Tela → Gráficos → Alterar configurações gráficas padrão → ligar \"Otimizações para jogos em janela\".");

            int? sep = Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation");
            if (sep != null && (sep.Value & 0x3) == 0)
                c.Add(area, Nivel.Atencao, Impacto.Medio, "Agendamento do processador em \"Serviços em segundo plano\"",
                    "Nesse modo o Windows dá a mesma prioridade às tarefas de fundo e ao programa que você está usando — o jogo perde para atualizações, antivírus etc.",
                    "Win + R → sysdm.cpl → Avançado → Desempenho: Configurações → aba Avançado → Agendamento do processador → \"Programas\".");

            if (Reg.Int(HKCU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") == 0)
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "Modo de Jogo desligado",
                    "O Modo de Jogo segura atualizações e tarefas de fundo enquanto o jogo está aberto.",
                    "Configurações → Jogos → Modo de Jogo → ligar.");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Modo de Jogo ligado");

            if (Reg.Int(HKCU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") == 1)
                c.Add(area, Nivel.Problema, Impacto.Medio, "Gravação em segundo plano do Xbox ligada",
                    "O Windows fica gravando os últimos minutos do jogo o tempo todo — gasta placa de vídeo e disco.",
                    "Configurações → Jogos → Capturas → desligar \"Gravar o que aconteceu\".");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Gravação em segundo plano do Xbox desligada");

            // Caixinha "Desabilitar otimizações de tela cheia" marcada em algum .exe
            var marcados = new List<string>();
            using (var k = Reg.Open(HKCU, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"))
                if (k != null)
                    foreach (var v in k.GetValueNames())
                        if ((k.GetValue(v) as string ?? "").Contains("DISABLEDXMAXIMIZEDWINDOWEDMODE")) marcados.Add(v);
            if (marcados.Count > 0)
            {
                var a = c.Add(area, Nivel.Info, Impacto.Nenhum, $"\"Desabilitar otimizações de tela cheia\" marcada em {marcados.Count} programa(s)",
                    "Só tem efeito quando o jogo está em TELA CHEIA exclusiva. Em tela cheia em janela/sem bordas ela não muda nada.");
                a.Tabela = new List<string[]> { new[] { "Programa" } };
                a.Tabela.AddRange(marcados.Select(x => new[] { x }));
            }
        }

        // ------------------------------------------------------------------ Cache de shaders
        public static void CacheShaders(Contexto c)
        {
            const string area = "Cache de shaders";
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var pastas = new (string rot, string caminho)[]
            {
                ("NVIDIA DirectX", Path.Combine(la, @"NVIDIA\DXCache")),
                ("NVIDIA OpenGL/Vulkan", Path.Combine(la, @"NVIDIA\GLCache")),
                ("NVIDIA (antigo)", Path.Combine(la, @"NVIDIA Corporation\NV_Cache")),
                ("AMD DirectX", Path.Combine(la, @"AMD\DxCache")),
                ("AMD DirectX 12", Path.Combine(la, @"AMD\DxcCache")),
                ("AMD Vulkan", Path.Combine(la, @"AMD\VkCache")),
                ("Windows (DirectX)", Path.Combine(la, "D3DSCache")),
            };
            double total = 0;
            var tab = new List<string[]> { new[] { "Cache", "Tamanho", "Pasta" } };
            foreach (var (rot, cam) in pastas)
            {
                if (!Directory.Exists(cam)) continue;
                double t = TamanhoPasta(cam) / GB;
                total += t;
                tab.Add(new[] { rot, Fmt.GB(t), cam });
            }
            c.Fato("Cache de shaders", Fmt.GB(total));
            c.CacheGB = total;
            bool nvidia = (c.GpuNome ?? "").IndexOf("nvidia", StringComparison.OrdinalIgnoreCase) >= 0;
            string como = nvidia
                ? "Painel de Controle da NVIDIA → Gerenciar configurações 3D → \"Tamanho do cache de shader\" → 10 GB. Depois, com os jogos fechados, apague o conteúdo da pasta NVIDIA\\DXCache (a 1ª partida depois pode engasgar um pouco enquanto o cache é refeito)."
                : "Com os jogos fechados, apague o conteúdo das pastas da tabela (a 1ª partida depois pode engasgar um pouco enquanto o cache é refeito).";

            Achado a;
            if (total > 30 || (total > 5 && c.LivreC >= 0 && c.LivreC < 30))
                a = c.Add(area, Nivel.Atencao, c.LivreC >= 0 && c.LivreC < 30 ? Impacto.Medio : Impacto.Baixo, $"Cache de shaders com {Fmt.GB(total)}",
                    "É o \"pré-cozido\" dos efeitos dos jogos. Em \"ilimitado\" ele cresce para sempre, ocupando o SSD à toa (não derruba FPS sozinho).", como);
            else
                a = c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Cache de shaders com tamanho normal ({Fmt.GB(total)})");
            if (tab.Count > 1) a.Tabela = tab;
        }

        static double TamanhoPasta(string dir)
        {
            double s = 0;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                    try { s += f.Length; } catch { }
            }
            catch { }
            return s;
        }

        // ------------------------------------------------------------------ Inicialização
        public static void Inicializacao(Contexto c)
        {
            const string area = "Programas que abrem com o Windows";
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
            const string aprov = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
            var itens = new List<(string nome, string origem, bool ativo)>();

            void Ler(RegistryHive hive, RegistryView view, string aprovado, string origem)
            {
                using (var k = Reg.Open(hive, run, view))
                {
                    if (k == null) return;
                    foreach (var v in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(v)) continue;
                        itens.Add((v, origem, Ativo(hive, aprov + aprovado, v)));
                    }
                }
            }
            Ler(HKCU, RegistryView.Registry64, "Run", "usuário");
            Ler(HKLM, RegistryView.Registry64, "Run", "todos os usuários");
            Ler(HKLM, RegistryView.Registry32, "Run32", "todos os usuários");

            foreach (var (hive, pasta) in new[] { (HKCU, Environment.GetFolderPath(Environment.SpecialFolder.Startup)),
                                                  (HKLM, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)) })
            {
                if (!Directory.Exists(pasta)) continue;
                foreach (var f in Directory.GetFiles(pasta))
                {
                    string n = Path.GetFileName(f);
                    if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    itens.Add((Path.GetFileNameWithoutExtension(f), "pasta Inicializar", Ativo(hive, aprov + "StartupFolder", n)));
                }
            }

            var ativos = itens.Where(i => i.ativo).ToList();
            c.Fato("Abrem com o Windows", $"{ativos.Count} programa(s) ativos ({itens.Count - ativos.Count} já desativados)");
            var a = ativos.Count > 12
                ? c.Add(area, Nivel.Atencao, Impacto.Baixo, $"{ativos.Count} programas abrindo junto com o Windows",
                    "Cada um come um pouco de RAM e CPU o tempo todo, inclusive durante o jogo.",
                    "Gerenciador de Tarefas (Ctrl + Shift + Esc) → Aplicativos de inicialização → desabilitar o que não precisa abrir sozinho. Não desabilite antivírus nem drivers de áudio/vídeo.")
                : c.Add(area, Nivel.Ok, Impacto.Nenhum, $"{ativos.Count} programas abrindo com o Windows (quantidade razoável)");
            if (ativos.Count > 0)
            {
                a.Tabela = new List<string[]> { new[] { "Programa", "Onde" } };
                a.Tabela.AddRange(ativos.OrderBy(i => i.nome).Select(i => new[] { i.nome, i.origem }));
            }
        }

        /// <summary>StartupApproved: 1º byte ímpar = desativado pelo usuário no Gerenciador de Tarefas.</summary>
        static bool Ativo(RegistryHive hive, string chave, string nome)
        {
            var b = Reg.Get(hive, chave, nome) as byte[];
            return b == null || b.Length == 0 || (b[0] & 1) == 0;
        }

        // ------------------------------------------------------------------ Programas abertos
        static readonly Dictionary<string, string> Conhecidos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["wallpaper32"] = "Wallpaper Engine — usa a placa de vídeo o tempo todo (pause ao jogar)",
            ["wallpaper64"] = "Wallpaper Engine — usa a placa de vídeo o tempo todo (pause ao jogar)",
            ["overwolf"] = "Overwolf — overlay que custa FPS",
            ["medal"] = "Medal.tv — grava clipes o tempo todo (custa FPS)",
            ["outplayed"] = "Outplayed — grava clipes o tempo todo (custa FPS)",
            ["icue"] = "Corsair iCUE — pesado; feche se não precisa do RGB",
            ["armourycrate.service"] = "ASUS Armoury Crate — pesado",
            ["armourycrate.usersessionhelper"] = "ASUS Armoury Crate — pesado",
            ["razerappengine"] = "Razer Synapse — pesado",
            ["nzxt cam"] = "NZXT CAM — overlay/monitor pesado",
            ["obs64"] = "OBS — se não estiver gravando, feche",
            ["onedrive"] = "OneDrive — pode sincronizar no meio do jogo",
            ["chrome"] = "Navegador",
            ["msedge"] = "Navegador",
            ["opera"] = "Navegador",
            ["firefox"] = "Navegador",
            ["brave"] = "Navegador",
            ["discord"] = "Discord — desligue a aceleração por hardware e o overlay se der engasgo",
            ["epicgameslauncher"] = "Epic Games — pode ficar fechado se não está jogando por ela",
        };
        static readonly string[] Pesados = { "wallpaper32", "wallpaper64", "overwolf", "medal", "outplayed", "icue", "armourycrate.service", "razerappengine", "nzxt cam" };

        public static void Processos(Contexto c)
        {
            const string area = "Programas abertos agora";
            var mem = new Dictionary<string, (double gb, int n)>(StringComparer.OrdinalIgnoreCase);
            int eu = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == eu) continue;
                    string n = p.ProcessName;
                    if (n == "Idle" || n == "System" || n == "Memory Compression" || n == "Registry") continue;
                    double g = p.PrivateMemorySize64 / GB;
                    mem.TryGetValue(n, out var acc);
                    mem[n] = (acc.gb + g, acc.n + 1);
                }
                catch { }
                finally { p.Dispose(); }
            }

            var pesados = Pesados.Where(mem.ContainsKey).Select(k => Conhecidos[k]).Distinct().ToList();
            if (pesados.Count > 0)
            {
                var a = c.Add(area, Nivel.Atencao, Impacto.Baixo, $"{pesados.Count} programa(s) aberto(s) que costumam pesar no jogo",
                    "Não são problema sozinhos, mas somam: overlays, gravadores e programas de RGB disputam CPU e placa de vídeo com o jogo.",
                    "Feche-os antes de jogar (ou desative a inicialização automática deles).");
                a.Tabela = new List<string[]> { new[] { "Programa" } };
                a.Tabela.AddRange(pesados.Select(x => new[] { x }));
            }

            var top = mem.OrderByDescending(kv => kv.Value.gb).Take(12).ToList();
            var t = c.Add(area, Nivel.Info, Impacto.Nenhum, "Os 12 programas que mais usam memória agora");
            t.Tabela = new List<string[]> { new[] { "Programa", "Memória", "Janelas/processos", "Observação" } };
            foreach (var kv in top)
                t.Tabela.Add(new[] { kv.Key, Fmt.GB(kv.Value.gb), kv.Value.n.ToString(), Conhecidos.TryGetValue(kv.Key, out var o) ? o : "" });
        }

        // ------------------------------------------------------------------ Jogos instalados
        static readonly Regex NaoJogo = new Regex(@"Redistributable|Proton|Steam Linux Runtime|Steamworks|SteamVR|Soundtrack|Dedicated Server|Wallpaper Engine|Battle\.net|Launcher|Riot Client|Vanguard|EA app|Ubisoft Connect|Uninstall", RegexOptions.IgnoreCase);

        public static void Jogos(Contexto c)
        {
            const string area = "Jogos instalados";
            var jogos = new List<(string nome, string loja, string pasta)>();

            // Steam
            string sp = Reg.Str(HKCU, @"Software\Valve\Steam", "SteamPath");
            if (!string.IsNullOrEmpty(sp))
            {
                sp = sp.Replace('/', '\\');
                var libs = new List<string> { sp };
                string vdf = Path.Combine(sp, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                foreach (var lib in libs.Select(l => l.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string dir = Path.Combine(lib, "steamapps");
                    if (!Directory.Exists(dir)) continue;
                    foreach (var acf in Directory.GetFiles(dir, "appmanifest_*.acf"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(acf);
                            string nome = Regex.Match(txt, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value;
                            string inst = Regex.Match(txt, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                            if (nome.Length == 0 || NaoJogo.IsMatch(nome)) continue;
                            jogos.Add((nome, "Steam", Path.Combine(dir, "common", inst)));
                        }
                        catch { }
                    }
                }
            }

            // Epic
            string epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (Directory.Exists(epic))
                foreach (var item in Directory.GetFiles(epic, "*.item"))
                {
                    try
                    {
                        string txt = File.ReadAllText(item);
                        string nome = Regex.Match(txt, "\"DisplayName\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value;
                        string loc = Regex.Match(txt, "\"InstallLocation\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\');
                        if (nome.Length == 0 || loc.Length == 0 || NaoJogo.IsMatch(nome)) continue;
                        jogos.Add((nome, "Epic", loc));
                    }
                    catch { }
                }

            // Battle.net, Riot, EA, Ubisoft, Rockstar (pelo "Programas e Recursos")
            var editoras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Blizzard Entertainment"] = "Battle.net", ["Riot Games, Inc"] = "Riot", ["Riot Games"] = "Riot",
                ["Electronic Arts"] = "EA", ["Ubisoft"] = "Ubisoft", ["Rockstar Games"] = "Rockstar", ["Activision"] = "Battle.net",
            };
            const string un = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (var (hive, view) in new[] { (HKLM, RegistryView.Registry64), (HKLM, RegistryView.Registry32), (HKCU, RegistryView.Registry64) })
                using (var k = Reg.Open(hive, un, view))
                {
                    if (k == null) continue;
                    foreach (var sub in k.GetSubKeyNames())
                        try
                        {
                            using (var s = k.OpenSubKey(sub))
                            {
                                string pub = s?.GetValue("Publisher") as string ?? "";
                                if (!editoras.TryGetValue(pub.Trim(), out var loja)) continue;
                                string nome = s.GetValue("DisplayName") as string ?? "";
                                string loc = (s.GetValue("InstallLocation") as string ?? "").Trim('"').Replace('/', '\\');
                                if (nome.Length == 0 || loc.Length < 3 || NaoJogo.IsMatch(nome)) continue;
                                jogos.Add((nome, loja, loc));
                            }
                        }
                        catch { }
                }

            jogos = jogos.GroupBy(j => j.pasta.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(j => j.nome).ToList();
            c.Fato("Jogos encontrados", jogos.Count.ToString());
            c.NomesJogos.AddRange(jogos.Select(j => j.nome));
            c.PastasJogos.AddRange(jogos.Select(j => new KeyValuePair<string, string>(j.nome, j.pasta)));
            if (jogos.Count == 0)
            {
                c.Add(area, Nivel.Info, Impacto.Nenhum, "Nenhum jogo encontrado (Steam, Epic, Battle.net, Riot, EA, Ubisoft)");
                return;
            }

            string Disco(string pasta) => pasta.Length > 0 && c.TipoDisco.TryGetValue(char.ToUpperInvariant(pasta[0]), out var t) ? t : "?";
            var emHD = jogos.Where(j => Disco(j.pasta) == "HD").ToList();
            if (emHD.Count > 0)
            {
                var a = c.Add(area, Nivel.Atencao, Impacto.Medio, $"{emHD.Count} jogo(s) instalado(s) em HD",
                    "Em HD o jogo demora a carregar e pode engasgar quando carrega mapa/texturas no meio da partida. Jogos competitivos deveriam ficar no SSD.",
                    "Steam: Biblioteca → botão direito no jogo → Propriedades → Arquivos instalados → Mover pasta de instalação. Battle.net/Epic: mover a pasta para o SSD e usar \"Localizar jogo\"/\"Verificar\".");
                a.Tabela = new List<string[]> { new[] { "Jogo", "Loja", "Pasta" } };
                a.Tabela.AddRange(emHD.Select(j => new[] { j.nome, j.loja, j.pasta }));
            }
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Todos os jogos encontrados estão em SSD");

            var lista = c.Add(area, Nivel.Info, Impacto.Nenhum, $"{jogos.Count} jogo(s) encontrado(s)");
            lista.Tabela = new List<string[]> { new[] { "Jogo", "Loja", "Disco", "Pasta" } };
            lista.Tabela.AddRange(jogos.Select(j => new[] { j.nome, j.loja, Disco(j.pasta), j.pasta }));
        }

        // ------------------------------------------------------------------ Overwatch (se existir)
        public static void Overwatch(Contexto c)
        {
            const string area = "Overwatch";
            string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Overwatch", "Settings", "Settings_v0.ini");
            if (!File.Exists(ini)) return;

            var cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in File.ReadAllLines(ini))
            {
                var m = Regex.Match(l, "^\\s*(\\w+)\\s*=\\s*\"?([^\"]*)\"?\\s*$");
                if (m.Success) cfg[m.Groups[1].Value] = m.Groups[2].Value;
            }
            string G(string k) => cfg.TryGetValue(k, out var v) ? v : null;
            int I(string k, int def = -1) => int.TryParse(G(k), out var v) ? v : def;

            string[] qual = { "Baixa", "Média", "Alta", "Ultra", "Épica" };
            int tex = I("TextureDetail"), cap = I("FrameRateCap"), reflex = I("ReflexMode");
            c.Fato("Overwatch", $"textura {(tex >= 0 && tex < qual.Length ? qual[tex] : "?")}, limite de FPS {cap}, Reflex {(reflex == 2 ? "Ligado + Boost" : reflex == 1 ? "Ligado" : reflex == 0 ? "Desligado" : "?")}");

            bool pcieLento = c.PcieGenMax > 0 && c.PcieGenMax <= 3 && c.PcieLarguraNativa > 0 && c.PcieLarguraNativa <= 8;
            if (tex >= 3 && c.VramGB > 0 && c.VramGB <= 8.5)
                c.Add(area, Nivel.Atencao, pcieLento ? Impacto.Alto : Impacto.Medio, $"Textura em {qual[Math.Min(tex, 4)]} com placa de {c.VramGB:0} GB" + (pcieLento ? " em PCIe 3.0" : ""),
                    "Textura no máximo enche a memória da placa de vídeo; quando estoura, o FPS cai de repente." +
                    (pcieLento ? $" Neste PC é pior: a placa está em PCIe {c.PcieGenMax:0}.0 x{c.PcieLarguraNativa}, então buscar o que não coube na placa é bem mais lento." : ""),
                    "Opções → Vídeo → Detalhe da textura → Alta.");
            else if (tex >= 0)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Textura em {(tex < qual.Length ? qual[tex] : tex.ToString())} — compatível com a placa");

            // Hz em que o jogo roda (o que está no próprio ini) vale mais que o do monitor principal
            int hz = I("FullScreenRefresh", 0) > 0 ? I("FullScreenRefresh") : c.HzPrincipal;
            if (cap > 0 && hz > 0 && cap > hz * 1.5)
                c.Add(area, Nivel.Info, Impacto.Baixo, $"Limite de FPS em {cap} com o jogo a {hz} Hz",
                    "Sem limite, a placa trabalha no máximo o tempo todo (mais calor e quadros menos estáveis). Limitar perto do Hz do monitor deixa o jogo mais constante; com o Reflex ligado o atraso continua baixo.",
                    $"Opções → Vídeo → Limite de taxa de quadros → Personalizado → {hz + 20}.");

            if (reflex == 0 && (c.GpuNome ?? "").IndexOf("nvidia", StringComparison.OrdinalIgnoreCase) >= 0)
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "NVIDIA Reflex desligado",
                    "O Reflex diminui o atraso entre o clique e a tela, de graça.", "Opções → Vídeo → NVIDIA Reflex → Ligado + Boost.");

            if (G("TripleBufferingEnabled") == "1")
                c.Add(area, Nivel.Info, Impacto.Baixo, "Buffer triplo ligado", "Aumenta um pouco o atraso. Em jogo competitivo, prefira desligado.", "Opções → Vídeo → Buffer triplo → Desligado.");
        }
    }
}
