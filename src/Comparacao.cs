using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace OtimizaPC
{
    /// <summary>Uma configuração que dá para comparar entre dois PCs (não depende do hardware).</summary>
    class ItemConfig
    {
        public string Chave, Grupo, Rotulo, Valor, Como;
        /// <summary>Valor usado na comparação (quando difere do que se mostra, ex.: FPS relativo ao monitor).</summary>
        public string Cmp;
        /// <summary>Se preenchido, o item é só informativo: não conta como igual/diferente (motivo).</summary>
        public string Pessoal;
    }

    /// <summary>
    /// Compara as configurações deste PC com as do PC de referência (o do Diego).
    /// A referência é gerada no PC do Diego com --exportar-referencia e vai embutida no .exe (referencia.txt).
    /// </summary>
    static class Comparacao
    {
        const RegistryHive HKLM = RegistryHive.LocalMachine, HKCU = RegistryHive.CurrentUser;
        const string Avancado = "Painel de Controle → Opções de Energia → Alterar configurações do plano → Alterar configurações de energia avançadas → ";
        const string Efeitos = "Win + R → sysdm.cpl → aba Avançado → Desempenho: Configurações → Efeitos visuais → ";

        public static List<ItemConfig> Ler()
        {
            var l = new List<ItemConfig>();
            void Add(string chave, string grupo, string rotulo, string valor, string como, string cmp = null, string pessoal = null) =>
                l.Add(new ItemConfig { Chave = chave, Grupo = grupo, Rotulo = rotulo, Valor = valor, Como = como, Cmp = cmp ?? valor, Pessoal = pessoal });
            string LD(bool ligado) => ligado ? "ligado" : "desligado";

            int.TryParse(Reg.Str(HKLM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild"), out int build);

            // ---------------- Energia
            const string g1 = "Energia";
            const string raiz = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
            var plano = Native.PlanoAtivo();
            string ativo = plano?.ToString().ToLowerInvariant() ?? "";
            var nomes = new Dictionary<string, string>
            {
                ["381b4222-f694-41f0-9685-ff5bb260df2e"] = "Equilibrado", ["8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"] = "Alto desempenho",
                ["a1841308-3541-4fab-bc81-f71556f20b4a"] = "Economia de energia", ["e9a42b02-d5df-448d-aa00-03f14749eb61"] = "Desempenho máximo",
            };
            Add("plano", g1, "Plano de energia", nomes.TryGetValue(ativo, out var np) ? np : "personalizado",
                "Painel de Controle → Opções de Energia → escolher o plano (se não aparecer, clicar em \"Mostrar planos adicionais\").");
            string ov = (Reg.Str(HKLM, raiz, "ActiveOverlayAcPowerScheme") ?? "").ToLowerInvariant();
            if (build >= 22000)
                Add("modo_energia", g1, "Modo de energia (Windows 11)",
                    ov == "ded574b5-45a0-4f42-8737-46345c09c238" ? "Melhor desempenho" : ov == "961cc777-2547-4f9d-8174-7d86181b8a7a" ? "Melhor eficiência energética" : "Equilibrado",
                    Win.ModoEnergia + ".");
            if (plano != null)
            {
                var g = plano.Value;
                const string P = "54533251-82be-4824-96c1-47b60b740d00";
                uint? v;
                if ((v = Native.Energia(g, P, "893dee8e-2bef-41e0-89c6-b55d0929964c")) != null)
                    Add("cpu_min", g1, "Estado mínimo do processador", $"{v}%", Avancado + "Gerenciamento de energia do processador → Estado mínimo do processador → Na tomada.");
                if ((v = Native.Energia(g, P, "bc5038f7-23e0-4960-96da-33abaf5935ec")) != null)
                    Add("cpu_max", g1, "Estado máximo do processador", $"{v}%", Avancado + "Gerenciamento de energia do processador → Estado máximo do processador → Na tomada.");
                string[] tn = { "desligado", "ligado", "agressivo", "eficiente", "eficiente agressivo", "agressivo garantido", "eficiente agressivo garantido" };
                if ((v = Native.Energia(g, P, "be337238-0d82-4146-a960-4f3749d470c7")) != null)
                    Add("turbo", g1, "Modo de turbo da CPU", v < tn.Length ? tn[v.Value] : v.ToString(),
                        "Opção escondida: no PowerShell como administrador, powercfg -attributes SUB_PROCESSOR PERFBOOSTMODE -ATTRIB_HIDE; depois " + Avancado + "Modo de aumento de desempenho do processador.");
                if ((v = Native.Energia(g, "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5")) != null)
                    Add("pcie", g1, "Economia de energia do PCIe", v == 0 ? "desligada" : v == 1 ? "moderada" : "máxima", Avancado + "PCI Express → Gerenciamento de energia do estado de link.");
                if ((v = Native.Energia(g, "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226")) != null)
                    Add("usb", g1, "Suspensão seletiva de USB", v == 0 ? "desligada" : "ligada", Avancado + "Configurações de USB → Configuração de suspensão seletiva de USB.",
                        pessoal: "só vale desligar se o mouse/headset der micro-travadas");
            }
            Add("hiberboot", g1, "Inicialização rápida", Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 1 ? "ligada" : "desligada",
                "Painel de Controle → Opções de Energia → Escolher a função dos botões de energia → Alterar configurações não disponíveis → \"Ligar inicialização rápida\".",
                pessoal: "não muda FPS (só o tempo para ligar)");

            // ---------------- Gráficos e jogos do Windows
            const string g2 = "Gráficos e jogos do Windows";
            string telaGraf = Win.GraficosPadrao + " → ";
            int? hags = Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            Add("hags", g2, "Agendamento de GPU acelerado por hardware (HAGS)", hags == 2 ? "ligado" : hags == 1 ? "desligado" : "padrão do Windows", telaGraf + "\"Agendamento de GPU acelerado por hardware\" → reiniciar.");
            string dx = Reg.Str(HKCU, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") ?? "";
            Add("janela", g2, "Otimizações para jogos em janela", build < 22000 ? "não existe no Windows 10" : dx.Contains("SwapEffectUpgradeEnable=1") ? "ligadas" : "desligadas",
                telaGraf + "\"Otimizações para jogos em janela\".");
            Add("modo_jogo", g2, "Modo de Jogo", Reg.Int(HKCU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") == 0 ? "desligado" : "ligado", "Configurações → Jogos → Modo de Jogo.");
            Add("gravacao", g2, "Gravação em segundo plano do Xbox", Reg.Int(HKCU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") == 1 ? "ligada" : "desligada",
                Win.Gravacao + ".");
            Add("gamedvr", g2, "Captura de jogo do Xbox (Game DVR)", Reg.Int(HKCU, @"System\GameConfigStore", "GameDVR_Enabled") == 0 ? "desligada" : "ligada",
                Win.CapturaXbox + ".");
            var dg = Wmi.Q("SELECT SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard").FirstOrDefault();
            if (dg != null)
                Add("hvci", g2, "Integridade de memória (isolamento de núcleo)", (dg["SecurityServicesRunning"] as uint[] ?? new uint[0]).Contains(2u) ? "ligada" : "desligada",
                    "Segurança do Windows → Segurança do dispositivo → Detalhes do isolamento de núcleo → Integridade de memória.",
                    pessoal: "decisão de segurança: desligada ganha um pouco de FPS, ligada protege mais");

            // ---------------- Opções de desempenho (sysdm.cpl)
            const string g3 = "Opções de desempenho (efeitos visuais e processador)";
            int? sep = Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation");
            if (sep != null)
                Add("agendamento", g3, "Agendamento do processador", $"{((sep.Value & 0x3) == 0 ? "Serviços em segundo plano" : "Programas")} ({sep})",
                    "Win + R → sysdm.cpl → Avançado → Desempenho: Configurações → aba Avançado → Agendamento do processador → \"Programas\". (O número entre parênteses é o ajuste fino; o \"Modo Games\" do Diego usa 38.)");
            int? fx = Reg.Int(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting");
            string[] fxn = { "Deixar o Windows escolher", "Melhor aparência", "Melhor desempenho", "Personalizado" };
            Add("efeitos", g3, "Efeitos visuais (opção geral)", fx >= 0 && fx <= 3 ? fxn[fx.Value] : fxn[0], Efeitos + "escolher a opção.");

            var mask = Reg.Get(HKCU, @"Control Panel\Desktop", "UserPreferencesMask") as byte[] ?? new byte[8];
            bool Bit(int b, int m) => mask.Length > b && (mask[b] & m) != 0;
            string Dw(string chave, string nome, bool padrao)
            {
                int? x = Reg.Int(HKCU, chave, nome);
                return LD(x == null ? padrao : x != 0);
            }
            void Ef(string chave, string rotulo, string valor) => Add(chave, g3, rotulo, valor, Efeitos + $"marcar/desmarcar \"{rotulo}\".");
            Ef("fx_minmax", "Animar janelas ao minimizar e maximizar", LD(Reg.Str(HKCU, @"Control Panel\Desktop\WindowMetrics", "MinAnimate") != "0"));
            Ef("fx_barra", "Animações na barra de tarefas", Dw(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", true));
            Ef("fx_menus", "Animar controles e elementos dentro de janelas / menus", LD(Bit(0, 0x02)));
            Ef("fx_combo", "Deslizar caixas de combinação ao abrir", LD(Bit(0, 0x04)));
            Ef("fx_rolagem", "Rolagem suave em caixas de listagem", LD(Bit(0, 0x08)));
            Ef("fx_esmaecer", "Esmaecer ou deslizar menus", LD(Bit(1, 0x02)));
            Ef("fx_itens", "Esmaecer itens de menu após clicar", LD(Bit(1, 0x04)));
            Ef("fx_dicas", "Esmaecer ou deslizar dicas de ferramenta", LD(Bit(1, 0x08)));
            Ef("fx_ponteiro", "Mostrar sombras sob o ponteiro do mouse", LD(Bit(1, 0x20)));
            Ef("fx_sombra_jan", "Mostrar sombras sob as janelas", LD(Bit(2, 0x04)));
            Ef("fx_icones", "Usar sombras subjacentes para rótulos de ícones", Dw(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", true));
            Ef("fx_selecao", "Mostrar retângulo de seleção translúcido", Dw(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", true));
            Ef("fx_peek", "Habilitar Espiar (Peek)", Dw(@"Software\Microsoft\Windows\DWM", "EnableAeroPeek", true));
            Ef("fx_arrastar", "Mostrar conteúdo da janela ao arrastar", LD(Reg.Str(HKCU, @"Control Panel\Desktop", "DragFullWindows") != "0"));
            Ef("fx_fontes", "Suavizar bordas das fontes de tela", LD(Reg.Str(HKCU, @"Control Panel\Desktop", "FontSmoothing") != "0"));
            Add("transparencia", g3, "Efeitos de transparência", Dw(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", true),
                "Configurações → Personalização → Cores → \"Efeitos de transparência\".");

            // ---------------- Memória
            const string g4 = "Memória";
            var cs = Wmi.Q("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem").FirstOrDefault();
            bool auto = cs != null && Convert.ToBoolean(cs["AutomaticManagedPagefile"]);
            var sets = Wmi.Q("SELECT InitialSize, MaximumSize FROM Win32_PageFileSetting");
            string pf = auto || sets.Any(s => Wmi.D(s, "InitialSize") == 0) ? "automático"
                : sets.Count == 0 ? "desligado"
                : $"fixo {sets.Sum(s => Wmi.D(s, "InitialSize")):0} MB";
            Add("paginacao", g4, "Arquivo de paginação", pf,
                "Win + R → sysdm.cpl → Avançado → Desempenho: Configurações → Avançado → Memória virtual: Alterar → desmarcar \"Gerenciar automaticamente\" → C: → Tamanho personalizado 16384 / 16384 → Definir → reiniciar.");

            // ---------------- Mouse e programas
            const string g5 = "Mouse e programas";
            string vel = Reg.Str(HKCU, @"Control Panel\Mouse", "MouseSpeed");
            Add("mouse", g5, "Aumentar a precisão do ponteiro (aceleração)", vel == "0" ? "desligada" : "ligada",
                Win.Mouse + ".");
            string disc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "settings.json");
            Add("discord", g5, "Aceleração por hardware do Discord",
                !File.Exists(disc) ? "sem Discord" : Regex.IsMatch(File.ReadAllText(disc), "\"enableHardwareAcceleration\"\\s*:\\s*false") ? "desligada" : "ligada",
                "Discord → Configurações → Avançado → \"Aceleração de hardware\".");

            // ---------------- Overwatch
            const string g6 = "Overwatch";
            var layers = new List<string>();
            using (var k = Reg.Open(HKCU, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"))
                if (k != null)
                    foreach (var n in k.GetValueNames())
                        if (n.EndsWith(@"\Overwatch.exe", StringComparison.OrdinalIgnoreCase)) layers.Add(k.GetValue(n) as string ?? "");
            string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Overwatch", "Settings", "Settings_v0.ini");
            bool temOw = File.Exists(ini) || layers.Count > 0;
            if (temOw)
            {
                Add("ow_fso", g6, "\"Desabilitar otimizações de tela cheia\" no Overwatch.exe",
                    layers.Any(x => x.Contains("DISABLEDXMAXIMIZEDWINDOWEDMODE")) ? "marcada" : "desmarcada",
                    "Botão direito no Overwatch.exe (na pasta _retail_ do jogo) → Propriedades → Compatibilidade → \"Desabilitar otimizações de tela cheia\". Só vale em TELA CHEIA.");
                string gp = "sem escolha";
                using (var k = Reg.Open(HKCU, @"Software\Microsoft\DirectX\UserGpuPreferences"))
                    if (k != null)
                        foreach (var n in k.GetValueNames().Where(n => n.EndsWith(@"\Overwatch.exe", StringComparison.OrdinalIgnoreCase)))
                        {
                            var m = Regex.Match(k.GetValue(n) as string ?? "", @"GpuPreference=(\d)");
                            if (m.Success) gp = m.Groups[1].Value == "2" ? "Alto desempenho" : m.Groups[1].Value == "1" ? "Economia de energia" : "Windows decide";
                        }
                Add("ow_gpu", g6, "Placa escolhida para o Overwatch (Configurações → Gráficos)", gp,
                    Win.GpuDoJogo("o Overwatch") + " (só faz diferença com duas placas de vídeo).");
            }
            if (File.Exists(ini))
            {
                var cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var linha in File.ReadAllLines(ini))
                {
                    var m = Regex.Match(linha, "^\\s*(\\w+)\\s*=\\s*\"?([^\"]*)\"?\\s*$");
                    if (m.Success) cfg[m.Groups[1].Value] = m.Groups[2].Value;
                }
                string G(string k) => cfg.TryGetValue(k, out var x) ? x : "";
                const string vid = "No jogo: Opções → Vídeo → ";
                Add("ow_modo", g6, "Modo de exibição", G("WindowMode") == "2" ? "Tela cheia" : G("WindowMode") == "1" ? "Janela sem bordas" : G("WindowMode") == "0" ? "Janela" : "?", vid + "Modo de exibição.");
                string[] q = { "Baixa", "Média", "Alta", "Ultra", "Épica" };
                Add("ow_textura", g6, "Detalhe da textura", int.TryParse(G("TextureDetail"), out var t) && t >= 0 && t < q.Length ? q[t] : G("TextureDetail"), vid + "Detalhe da textura.");
                Add("ow_reflex", g6, "NVIDIA Reflex", G("ReflexMode") == "2" ? "Ligado + Boost" : G("ReflexMode") == "1" ? "Ligado" : G("ReflexMode") == "0" ? "Desligado" : "?", vid + "NVIDIA Reflex.");
                Add("ow_triplo", g6, "Buffer triplo", G("TripleBufferingEnabled") == "1" ? "ligado" : "desligado", vid + "Buffer triplo.");
                Add("ow_aniso", g6, "Filtro anisotrópico", G("MaxAnisotropy") is var a && a.Length > 0 ? $"{a}x" : "?", vid + "Qualidade da filtragem de textura.");
                int hz = HzPrincipal();
                int.TryParse(G("FrameRateCap"), out int cap);
                string rel = hz <= 0 ? G("FrameRateCap")
                    : cap <= 0 ? "sem limite"
                    : cap < hz - 1 ? "abaixo do Hz do monitor"
                    : cap <= hz * 1.5 ? "perto do Hz do monitor"
                    : "bem acima do Hz do monitor";
                Add("ow_fps", g6, "Limite de FPS (comparado com o Hz de cada monitor)", hz > 0 ? $"{(cap > 0 ? cap.ToString() : "sem limite")} — monitor de {hz} Hz ({rel})" : G("FrameRateCap"),
                    vid + "Limite de taxa de quadros. Acima do Hz do monitor = menos atraso; mas com processador fraco, limitar num valor que o PC segura estável deixa o jogo mais constante.",
                    cmp: rel);
            }
            return l;
        }

        // ---------------- referência: exportar (no PC do Diego) e ler (embutida no .exe)
        public const string NomeRecurso = "referencia.txt";

        public static void Exportar(string arquivo, string nome)
        {
            var linhas = new List<string> { $"#nome={nome}", $"#data={DateTime.Now:dd/MM/yyyy}", $"#pc={Environment.MachineName}" };
            linhas.AddRange(Ler().Select(i => $"{i.Chave}\t{i.Valor}\t{i.Cmp}"));
            File.WriteAllLines(arquivo, linhas, new UTF8Encoding(false));
        }

        public static (string nome, string data, Dictionary<string, (string valor, string cmp)> vals)? Embutida()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(NomeRecurso))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    string nome = "referência", data = "";
                    var d = new Dictionary<string, (string, string)>();
                    string linha;
                    while ((linha = r.ReadLine()) != null)
                    {
                        if (linha.StartsWith("#nome=")) nome = linha.Substring(6);
                        else if (linha.StartsWith("#data=")) data = linha.Substring(6);
                        else if (!linha.StartsWith("#") && linha.Contains('\t'))
                        {
                            var p = linha.Split('\t');
                            d[p[0]] = (p[1], p.Length > 2 ? p[2] : p[1]);
                        }
                    }
                    return (nome, data, d);
                }
            }
        }

        /// <summary>Hz atual do monitor principal (0 se não der para ler).</summary>
        static int HzPrincipal()
        {
            var dm = Native.NovoDM();
            return Native.EnumDisplaySettings(null, -1, ref dm) ? dm.dmDisplayFrequency : 0;
        }

        static bool NaoExiste(string v) => v == "sem Discord" || v.StartsWith("não existe");

        /// <summary>Monta a seção de comparação do relatório.</summary>
        public static void Comparar(Contexto c)
        {
            var refe = Embutida();
            if (refe == null) return;
            var (nome, data, vals) = refe.Value;
            c.RefNome = nome;
            c.RefData = data;
            foreach (var i in Ler())
            {
                if (!vals.TryGetValue(i.Chave, out var rv)) continue;
                int estado = i.Pessoal != null ? 3
                    : NaoExiste(i.Valor) || NaoExiste(rv.valor) ? 0
                    : string.Equals(i.Cmp, rv.cmp, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                c.Comparacao.Add(new LinhaComparacao
                {
                    Grupo = i.Grupo, Rotulo = i.Rotulo, Aqui = i.Valor, Referencia = rv.valor,
                    Estado = estado, Como = i.Como, Nota = i.Pessoal,
                });
            }
        }
    }

    class LinhaComparacao
    {
        public string Grupo, Rotulo, Aqui, Referencia, Como, Nota;
        public int Estado; // 0 = não existe num dos PCs, 1 = igual, 2 = diferente, 3 = só informativo (decisão pessoal)
    }
}
