using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;

namespace OtimizaPC
{
    /// <summary>Placa ao vivo (nvidia-smi), segurança (VBS), periféricos, rede e o painel "Uso agora".</summary>
    static partial class Checks
    {
        // ------------------------------------------------------------------ nvidia-smi
        static readonly string[] CamposNvidia =
        {
            "name", "temperature.gpu", "utilization.gpu", "memory.used", "memory.total", "power.draw", "power.default_limit",
            "enforced.power.limit", "clocks.gr", "clocks.max.gr", "pcie.link.gen.current", "pcie.link.gen.max",
            "pcie.link.width.current", "pcie.link.width.max", "clocks_event_reasons.active", "fan.speed",
        };

        static Dictionary<string, string> LerNvidia()
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");
            if (!File.Exists(exe)) return null;
            string Rodar(string campos)
            {
                var psi = new ProcessStartInfo(exe, $"--query-gpu={campos} --format=csv,noheader,nounits")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    return p.ExitCode == 0 ? o : null;
                }
            }
            var campos = CamposNvidia.ToArray();
            string saida = Rodar(string.Join(",", campos));
            if (saida == null) // driver antigo: nome antigo do campo
            {
                campos[Array.IndexOf(campos, "clocks_event_reasons.active")] = "clocks_throttle_reasons.active";
                saida = Rodar(string.Join(",", campos));
            }
            if (string.IsNullOrWhiteSpace(saida)) return null;
            var vals = saida.Split('\n')[0].Split(',').Select(s => s.Trim()).ToArray();
            var d = new Dictionary<string, string>();
            for (int i = 0; i < Math.Min(vals.Length, CamposNvidia.Length); i++) d[CamposNvidia[i]] = vals[i];
            return d;
        }

        static double N(Dictionary<string, string> d, string k) =>
            d != null && d.TryGetValue(k, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : double.NaN;

        public static void GpuAoVivo(Contexto c)
        {
            const string area = "Placa de vídeo";
            var d = c.Nvidia = LerNvidia();
            if (d == null) return;

            double temp = N(d, "temperature.gpu"), uso = N(d, "utilization.gpu"), draw = N(d, "power.draw"),
                   lim = N(d, "enforced.power.limit"), limPadrao = N(d, "power.default_limit"),
                   genCur = N(d, "pcie.link.gen.current"), genMax = N(d, "pcie.link.gen.max"),
                   wCur = N(d, "pcie.link.width.current"), wMax = N(d, "pcie.link.width.max");
            c.Fato("Placa agora", $"{temp:0} °C, {uso:0}% de uso, {draw:0} de {lim:0} W, PCIe {genCur:0}.0 x{wCur:0} (máx. {genMax:0}.0 x{wMax:0})");

            // Largura do PCIe: a geração cai sozinha em repouso (normal), a LARGURA não.
            // nvidia-smi mostra x16 como máximo até em placas que só têm 8 pistas, então usamos a largura nativa conhecida.
            string nome = d["name"];
            int esperado = Regex.IsMatch(nome, @"(RTX|GTX)\s*(3050|4050|4060|5050|5060)", RegexOptions.IgnoreCase) ? 8 : (int)wMax;
            if (!c.Notebook && !double.IsNaN(wCur) && wCur < esperado)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"Placa de vídeo conectada em x{wCur:0}, mas deveria estar em x{esperado}",
                    "A placa está conversando com o PC por menos \"pistas\" do que deveria. Causas comuns: placa no slot de baixo (que é x4), placa mal encaixada, cabo riser ruim (gabinete com placa na vertical) ou poeira no slot.",
                    "Desligue o PC, tire a placa e encaixe no slot PCIe de CIMA (o mais perto do processador), até o clique da trava. Se usa riser, teste sem ele.");
            else if (!double.IsNaN(wCur))
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Encaixe PCIe ok (x{wCur:0}{(esperado == 8 ? ", que é o máximo desta placa" : "")})",
                    genCur < genMax ? $"A geração aparece {genCur:0}.0 porque a placa está em repouso — ela sobe para {genMax:0}.0 sozinha no jogo." : null);

            if (!double.IsNaN(lim) && !double.IsNaN(limPadrao) && lim < limPadrao * 0.9)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Limite de energia da placa reduzido: {lim:0} W (o padrão é {limPadrao:0} W)",
                    "Alguém (ou um programa como o MSI Afterburner) baixou o limite de energia. A placa fica mais fria, mas perde FPS.",
                    "No MSI Afterburner (ou similar), volte o \"Power Limit\" para 100%.");

            long razoes = 0;
            if (d.TryGetValue("clocks_event_reasons.active", out var hex) && hex.StartsWith("0x"))
                long.TryParse(hex.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out razoes);
            if ((razoes & (0x20 | 0x40)) != 0)
                c.Add(area, Nivel.Problema, Impacto.Medio, "Placa de vídeo segurando o clock por TEMPERATURA",
                    $"Agora está a {temp:0} °C e o driver já está reduzindo a velocidade para não esquentar mais.",
                    "Limpar a poeira das ventoinhas, melhorar a ventilação do gabinete; em placa antiga, trocar a pasta térmica.");
            else if (temp >= 83)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Placa de vídeo quente: {temp:0} °C",
                    "Acima de ~83 °C a maioria das placas começa a reduzir o clock.",
                    "Limpar a poeira das ventoinhas e conferir a ventilação do gabinete.");

            c.PcieGenMax = genMax; c.PcieLargura = wCur; c.PcieLarguraNativa = esperado;
            if (!double.IsNaN(genMax) && genMax <= 3 && esperado <= 8 && !c.Notebook)
                c.Add(area, Nivel.Info, Impacto.Medio, $"Placa de {esperado} pistas numa placa-mãe PCIe {genMax:0}.0 — metade da banda",
                    $"Esta placa foi feita para PCIe 4.0 x{esperado}. Num slot PCIe {genMax:0}.0 ela roda com metade da velocidade de comunicação. No dia a dia quase não muda, mas QUANDO A MEMÓRIA DA PLACA ESTOURA (texturas no máximo) a queda de FPS é bem mais forte do que num PC novo.",
                    "Evite estourar a VRAM: textura em Alta (não Ultra) com placa de 6–8 GB.");

            // ---- Undervolt: só faz sentido avaliar com a placa trabalhando
            bool carga = uso >= 70;
            bool porEnergia = (razoes & 0x4) != 0, porCalor = (razoes & (0x20 | 0x40)) != 0;
            const string comoUv = "Com o MSI Afterburner (Ctrl + F abre a curva): escolha um ponto de ~850–900 mV, puxe a frequência dele até o clock que a placa já atinge hoje, achate a curva à direita e aplique. " +
                                  "Teste jogando 1–2 h; se o jogo fechar ou travar, suba 25 mV. Desfazer = botão Reset. Não estraga a placa (só baixa a tensão), mas exige teste.";
            if (carga && (porEnergia || porCalor))
                c.Add("Undervolt da placa de vídeo", Nivel.Info, Impacto.Medio,
                    porCalor ? $"Undervolt recomendado: a placa está segurando por TEMPERATURA ({temp:0} °C)" : $"Undervolt recomendado: a placa está batendo no limite de ENERGIA ({draw:0} de {lim:0} W)",
                    "Undervolt = fazer a placa trabalhar no mesmo clock com menos tensão. Como ela está limitada por " + (porCalor ? "calor" : "energia") +
                    ", gastar menos por clock deixa o clock subir/ficar estável: costuma dar o mesmo FPS ou um pouco mais, com menos calor e barulho.", comoUv);
            else if (carga)
                c.Add("Undervolt da placa de vídeo", Nivel.Ok, Impacto.Nenhum, "Placa sem limitação de energia ou calor agora — undervolt seria só para baixar temperatura/barulho");
            else
                c.Add("Undervolt da placa de vídeo", Nivel.Info, Impacto.Nenhum, "Para saber se vale undervolt, rode com o jogo aberto",
                    "A avaliação depende de ver a placa trabalhando: se ela bate no limite de energia ou de temperatura jogando, undervolt ajuda. Parada, não dá para saber.");

            c.Add(area, Nivel.Info, Impacto.Nenhum, "Temperatura e uso medidos agora" + (carga ? " (placa em uso)" : ", com a placa parada"),
                "Para ver como a placa se comporta jogando, rode o programa com o jogo aberto (no menu ou num treino).");

            // ---- Resizable BAR: tamanho da janela BAR1 (256 MB = desligado)
            c.BarMB = LerBar1MB();
        }

        static double LerBar1MB()
        {
            try
            {
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");
                var psi = new ProcessStartInfo(exe, "-q -d MEMORY") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    var m = Regex.Match(o, @"BAR1 Memory Usage\s+Total\s*:\s*(\d+)\s*MiB");
                    return m.Success ? double.Parse(m.Groups[1].Value) : -1;
                }
            }
            catch { return -1; }
        }

        // ------------------------------------------------------------------ BIOS: o que dá para saber pelo Windows
        public static void Bios(Contexto c)
        {
            const string area = "BIOS (o que dá para ver pelo Windows)";
            var tab = new List<string[]> { new[] { "Recurso", "Neste PC", "Existe para esta placa/processador?", "Para que serve" } };

            // Versão da BIOS
            var bios = Wmi.Q("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
            DateTime? dataBios = null;
            if (bios != null)
            {
                try { dataBios = System.Management.ManagementDateTimeConverter.ToDateTime(Wmi.S(bios, "ReleaseDate")); } catch { }
                tab.Add(new[] { "Versão da BIOS", $"{Wmi.S(bios, "SMBIOSBIOSVersion")}{(dataBios != null ? $" de {dataBios:dd/MM/yyyy}" : "")}", "—", "Atualizar traz correções, suporte a processadores novos e às vezes o Resizable BAR" });
            }

            // UEFI × Legacy
            int fw = Native.TipoFirmware();
            string fwTxt = fw == 2 ? "UEFI" : fw == 1 ? "Legacy/CSM (modo antigo)" : "?";
            tab.Add(new[] { "Modo de inicialização", fwTxt, "—", "UEFI é necessário para Secure Boot e Resizable BAR" });

            // Secure Boot
            int? sb = Reg.Int(HKLM, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            string sbTxt = fw != 2 ? "indisponível (precisa de UEFI)" : sb == 1 ? "ligado" : sb == 0 ? "desligado" : "?";
            tab.Add(new[] { "Secure Boot", sbTxt, fw == 2 ? "sim" : "só depois de passar para UEFI", "Exigido por alguns anti-cheats (Valorant no Windows 11, Battlefield 6, Call of Duty recentes)" });

            // Resizable BAR
            string nomeGpu = c.GpuNome ?? "";
            bool gpuNvidia = nomeGpu.IndexOf("nvidia", StringComparison.OrdinalIgnoreCase) >= 0;
            bool? gpuRebar = gpuNvidia ? Regex.IsMatch(nomeGpu, @"RTX\s*(30|40|50)\d\d", RegexOptions.IgnoreCase) : (bool?)null;
            bool? platRebar = null;
            if (c.CpuIntel && c.CpuGeracao > 0) platRebar = c.CpuGeracao >= 10;
            else if (c.CpuAmd && c.CpuGeracao > 0) platRebar = c.CpuGeracao >= 3 && !(c.CpuGeracao == 3 && Regex.IsMatch(c.CpuNome, @"\d{4}G", RegexOptions.IgnoreCase));
            string rebarTxt = c.BarMB > 300 ? "ligado" : c.BarMB > 0 ? "desligado" : "não deu para ler (só em placa NVIDIA)";
            string rebarExiste = gpuRebar == false ? "não — a placa de vídeo não suporta (só RTX 30/40/50)"
                : platRebar == false ? $"não — o processador/plataforma é antigo demais (precisa Intel 10ª geração+ ou Ryzen 3000+)"
                : platRebar == true ? "sim (pode exigir atualizar a BIOS)" : "?";
            tab.Add(new[] { "Resizable BAR", rebarTxt, rebarExiste, "Deixa o processador enxergar toda a memória da placa: 0–5% de FPS, mais em alguns jogos" });

            // Memória acima do padrão (XMP/EXPO)
            bool? oc = MemoriaOcPermitida(c);
            tab.Add(new[] { "XMP/EXPO acima do padrão do processador", "veja a seção Memória RAM",
                oc == true ? $"sim (chipset {c.Chipset})" : oc == false ? $"não — o chipset {c.Chipset} trava a memória no padrão do processador" : "?",
                "Memória na velocidade de fábrica dos pentes" });

            // Virtualização
            var cs = Wmi.Q("SELECT HypervisorPresent FROM Win32_ComputerSystem").FirstOrDefault();
            var pr = Wmi.Q("SELECT VirtualizationFirmwareEnabled FROM Win32_Processor").FirstOrDefault();
            bool hv = cs != null && Wmi.S(cs, "HypervisorPresent") == "True";
            bool vt = hv || (pr != null && Wmi.S(pr, "VirtualizationFirmwareEnabled") == "True");
            tab.Add(new[] { "Virtualização (VT-x / SVM)", vt ? "ligada" : "desligada", "—", "Só importa para emuladores de Android, WSL e máquinas virtuais. Não muda FPS" });

            c.Add(area, Nivel.Info, Impacto.Nenhum, "Resumo da BIOS",
                "O Windows mostra só parte da BIOS. Coisas como curva das ventoinhas, PBO/overclock e limites de energia do processador não aparecem aqui.").Tabela = tab;

            // Achados
            if (c.BarMB > 0 && c.BarMB <= 300 && gpuRebar == true && platRebar == true && !c.Notebook)
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "Resizable BAR desligado, mas esta placa e este processador suportam",
                    "É ganho pequeno (0–5% na maioria dos jogos), mas de graça." + (fw != 2 ? " Neste PC o Windows está em modo Legacy: antes é preciso converter o disco para GPT (mbr2gpt) e ligar UEFI — é um passo avançado, com risco se feito errado." : ""),
                    $"Na BIOS da {(c.PlacaMae.Length > 0 ? c.PlacaMae : "placa-mãe")}: ligar \"Above 4G Decoding\" e \"Re-Size BAR Support\" (às vezes fica em PCI Subsystem Settings). Se não existir a opção, atualizar a BIOS pelo site do fabricante.");
            else if (c.BarMB > 300)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Resizable BAR ligado");

            var exigem = c.NomesJogos.Where(n => Regex.IsMatch(n, @"VALORANT|Battlefield.*6|Call of Duty", RegexOptions.IgnoreCase)).ToList();
            if (sb != 1 && exigem.Count > 0)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Secure Boot {(fw == 2 ? "desligado" : "indisponível")} e há jogo que pode exigir ({string.Join(", ", exigem)})",
                    "Esses jogos usam anti-cheat que pode recusar abrir sem Secure Boot (e TPM 2.0).",
                    fw == 2 ? "Na BIOS: Boot → Secure Boot → Enabled (às vezes é preciso escolher \"Windows UEFI mode\" e restaurar as chaves de fábrica)."
                            : "O Windows está em modo Legacy: precisa converter o disco para GPT (mbr2gpt) e ligar UEFI antes. Passo avançado.");

            if (dataBios != null && (DateTime.Now - dataBios.Value).TotalDays > 4 * 365 && !c.Notebook && !c.CpuAntiga)
                c.Add(area, Nivel.Info, Impacto.Baixo, $"BIOS de {dataBios:yyyy} — bem desatualizada",
                    "Atualizações de BIOS trazem correções de estabilidade, memória e às vezes recursos novos como o Resizable BAR.",
                    $"Procure \"{(c.PlacaMae.Length > 0 ? c.PlacaMae : "modelo da placa-mãe")} BIOS\" no site do fabricante. Siga as instruções dele (pen drive, sem desligar no meio).");
        }

        // ------------------------------------------------------------------ Placa de vídeo escolhida por jogo (Configurações → Gráficos)
        public static void GpuPorJogo(Contexto c)
        {
            const string area = "Placa de vídeo por jogo";
            // Cada linha: caminho do .exe = "GpuPreference=2;" (0 = Windows decide, 1 = economia, 2 = alto desempenho)
            var prefs = new List<(string exe, int pref)>();
            using (var k = Reg.Open(HKCU, @"Software\Microsoft\DirectX\UserGpuPreferences"))
                if (k != null)
                    foreach (var v in k.GetValueNames())
                    {
                        if (v.Equals("DirectXUserGlobalSettings", StringComparison.OrdinalIgnoreCase)) continue;
                        var m = Regex.Match(k.GetValue(v) as string ?? "", @"GpuPreference=(\d)");
                        prefs.Add((v, m.Success ? int.Parse(m.Groups[1].Value) : 0));
                    }

            string[] nomePref = { "Windows decide", "Economia de energia", "Alto desempenho" };
            // Para cada jogo instalado, a escolha mais "fraca" entre os .exe dentro da pasta dele
            var linhas = new List<(string jogo, string escolha, int pref)>();
            foreach (var j in c.PastasJogos)
            {
                string pasta = j.Value.TrimEnd('\\') + "\\";
                var dele = prefs.Where(p => p.exe.StartsWith(pasta, StringComparison.OrdinalIgnoreCase)).ToList();
                if (dele.Count == 0) linhas.Add((j.Key, "sem escolha (Windows decide)", 0));
                else
                {
                    int pior = dele.Any(p => p.pref == 1) ? 1 : dele.Max(p => p.pref);
                    linhas.Add((j.Key, nomePref[Math.Min(pior, 2)], pior));
                }
            }
            int altos = linhas.Count(l => l.pref == 2);
            c.Fato("Placa por jogo", $"{altos} de {linhas.Count} jogos em \"Alto desempenho\"" + (c.DuasGpus ? "" : " (com uma placa só, não faz diferença)"));

            const string como = "Configurações → Sistema → Tela → Gráficos → escolha o jogo (ou \"Procurar\" e aponte o .exe) → Opções → \"Alto desempenho\" → Salvar.";
            var economia = linhas.Where(l => l.pref == 1).ToList();
            var semEscolha = linhas.Where(l => l.pref == 0).ToList();

            if (c.DuasGpus && economia.Count > 0)
            {
                var a = c.Add(area, Nivel.Problema, c.Notebook ? Impacto.Alto : Impacto.Medio, $"{economia.Count} jogo(s) forçados na placa INTEGRADA (\"Economia de energia\")",
                    $"Estes jogos estão marcados para rodar no vídeo integrado do processador em vez da {c.GpuNome}. Rodam com uma fração do FPS.", como);
                a.Tabela = new List<string[]> { new[] { "Jogo" } };
                a.Tabela.AddRange(economia.Select(l => new[] { l.jogo }));
            }
            if (c.DuasGpus && semEscolha.Count > 0)
            {
                var a = c.Add(area, Nivel.Atencao, c.Notebook ? Impacto.Alto : Impacto.Medio, $"{semEscolha.Count} jogo(s) sem placa escolhida — o Windows pode abrir na integrada",
                    $"Este PC tem duas placas de vídeo (a integrada e a {c.GpuNome}). Sem escolha, o Windows às vezes abre o jogo na integrada, que é bem mais fraca. Marcar \"Alto desempenho\" garante a placa certa.", como);
                a.Tabela = new List<string[]> { new[] { "Jogo" } };
                a.Tabela.AddRange(semEscolha.Select(l => new[] { l.jogo }));
            }
            if (c.DuasGpus && economia.Count == 0 && semEscolha.Count == 0 && linhas.Count > 0)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Todos os jogos encontrados estão em \"Alto desempenho\"");

            if (!c.DuasGpus && linhas.Count > 0)
            {
                var a = c.Add(area, Nivel.Info, Impacto.Nenhum, $"{altos} de {linhas.Count} jogo(s) marcados em \"Alto desempenho\" — neste PC não faz diferença",
                    $"Esta escolha só importa em PC com duas placas de vídeo (notebook, ou desktop com o vídeo integrado do processador ligado). Aqui o Windows só enxerga a {c.GpuNome}, então todo jogo já roda nela.");
                a.Tabela = new List<string[]> { new[] { "Jogo", "Escolha" } };
                a.Tabela.AddRange(linhas.OrderByDescending(l => l.pref).ThenBy(l => l.jogo).Select(l => new[] { l.jogo, l.escolha }));
            }
        }

        // ------------------------------------------------------------------ Segurança que custa FPS (VBS / integridade de memória)
        public static void Seguranca(Contexto c)
        {
            const string area = "Segurança do Windows × desempenho";
            var dg = Wmi.Q("SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard").FirstOrDefault();
            if (dg == null) return;
            bool vbs = Wmi.D(dg, "VirtualizationBasedSecurityStatus") == 2;
            bool hvci = (dg["SecurityServicesRunning"] as uint[] ?? new uint[0]).Contains(2u);
            c.Fato("Isolamento de núcleo", $"VBS {(vbs ? "ligado" : "desligado")}, integridade de memória {(hvci ? "ligada" : "desligada")}");

            if (hvci)
                c.Add(area, Nivel.Info, Impacto.Medio, "Integridade de memória ligada (decisão sua)",
                    "É uma proteção do Windows contra drivers maliciosos. Em troca, custa uns 5–10% de FPS em alguns jogos — a própria Microsoft cita desligá-la como opção para quem prioriza desempenho. " +
                    "É troca de segurança por FPS: só desligue se entender isso. Alguns anti-cheats e jogos pedem recursos de segurança ligados; se algum reclamar, religue.",
                    "Segurança do Windows → Segurança do dispositivo → Detalhes do isolamento de núcleo → Integridade de memória → Desativado → reiniciar.");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Integridade de memória desligada (sem custo de FPS)");
        }

        // ------------------------------------------------------------------ Mouse, Discord, inicialização rápida
        public static void Perifericos(Contexto c)
        {
            const string area = "Mouse, Discord e inicialização";

            string vel = Reg.Str(HKCU, @"Control Panel\Mouse", "MouseSpeed");
            if (vel == "1" || vel == "2")
                c.Add(area, Nivel.Atencao, Impacto.Baixo, "\"Aumentar a precisão do ponteiro\" ligado (aceleração do mouse)",
                    "Com isso, o quanto a mira anda depende da VELOCIDADE do movimento, não só da distância — atrapalha a memória muscular em jogo de tiro. (Jogos com \"raw input\" ignoram, mas muitos não.)",
                    "Configurações → Bluetooth e dispositivos → Mouse → Configurações adicionais do mouse → Opções do ponteiro → desmarcar \"Aumentar a precisão do ponteiro\".");
            else if (vel == "0")
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Aceleração do mouse desligada");

            string disc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "settings.json");
            if (File.Exists(disc))
            {
                bool desligada = Regex.IsMatch(File.ReadAllText(disc), "\"enableHardwareAcceleration\"\\s*:\\s*false");
                if (desligada)
                    c.Add(area, Nivel.Ok, Impacto.Nenhum, "Aceleração por hardware do Discord desligada");
                else
                    c.Add(area, Nivel.Info, Impacto.Baixo, "Aceleração por hardware do Discord ligada",
                        "O Discord usa a placa de vídeo para desenhar a própria janela e as transmissões. Em placa mais fraca, ou se o jogo engasga com o Discord aberto, desligar ajuda.",
                        "Discord → Configurações (engrenagem) → Avançado → desligar \"Aceleração de hardware\".");
            }

            if (Reg.Int(RegistryHiveLM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 1)
                c.Add(area, Nivel.Info, Impacto.Nenhum, "Inicialização rápida do Windows ligada",
                    "Com ela, \"Desligar\" não zera o Windows de verdade (é meio hibernação). Por isso o PC pode aparecer como ligado há vários dias. Para limpar a memória, use \"Reiniciar\".");
        }

        const Microsoft.Win32.RegistryHive RegistryHiveLM = Microsoft.Win32.RegistryHive.LocalMachine;

        // ------------------------------------------------------------------ Rede
        public static void Rede(Contexto c)
        {
            const string area = "Internet e rede";
            var ativas = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel
                         && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .ToList();
            if (ativas.Count == 0) { c.Add(area, Nivel.Info, Impacto.Nenhum, "Nenhuma conexão com a internet encontrada"); return; }

            var nic = ativas.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet) ?? ativas[0];
            bool wifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            var gw = nic.GetIPProperties().GatewayAddresses.First(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Address;
            string velo = nic.Speed > 0 ? $"{nic.Speed / 1_000_000} Mbps" : "?";
            c.Fato("Conexão", $"{(wifi ? "Wi-Fi" : "cabo")} — {nic.Description} ({velo})");

            var roteador = Pingar(gw, 20);
            var internet = Pingar(IPAddress.Parse("1.1.1.1"), 10);
            c.Fato("Ping", $"roteador {roteador.media:0.0} ms (oscilação {roteador.oscilacao:0.0} ms, perda {roteador.perda}/20); internet (1.1.1.1) {internet.media:0} ms (oscilação {internet.oscilacao:0.0} ms, perda {internet.perda}/10)");

            if (wifi)
                c.Add(area, Nivel.Atencao, Impacto.Medio, "Jogando no Wi-Fi",
                    "Wi-Fi tem variação de ping e perda de pacote que o cabo não tem — em jogo online aparece como \"teleporte\" e tiro que não registra.",
                    "Se der, use cabo de rede. Se não der: roteador perto e sem paredes, rede de 5 GHz, ou adaptador de rede pela tomada (powerline).");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Conectado por cabo ({velo})");

            if (roteador.perda > 0 || internet.perda > 0)
                c.Add(area, Nivel.Problema, Impacto.Medio, $"Perda de pacotes (roteador {roteador.perda}/20, internet {internet.perda}/10)",
                    "Pacote perdido em jogo vira travada, \"teleporte\" ou habilidade que não sai.",
                    roteador.perda > 0 ? "Perdeu até para o roteador: problema é a rede de casa (Wi-Fi, cabo ou o próprio roteador). Teste com cabo e reinicie o roteador."
                                       : "Para o roteador está limpo: o problema é da operadora. Vale reclamar com ela, mostrando o teste.");
            else if (roteador.oscilacao > 5)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Ping instável até o roteador (oscilação de {roteador.oscilacao:0.0} ms)",
                    "Até o roteador o ping deveria ser quase constante (menos de 2 ms). Oscilação alta aqui é Wi-Fi fraco ou rede congestionada em casa.",
                    "Cabo de rede, ou aproximar o PC do roteador / usar 5 GHz.");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Ping estável ({internet.media:0} ms até a internet)");
        }

        static (double media, double oscilacao, int perda) Pingar(IPAddress ip, int n)
        {
            var t = new List<double>();
            int perda = 0;
            using (var p = new Ping())
                for (int i = 0; i < n; i++)
                {
                    try
                    {
                        var r = p.Send(ip, 1000);
                        if (r.Status == IPStatus.Success) t.Add(r.RoundtripTime); else perda++;
                    }
                    catch { perda++; }
                    Thread.Sleep(50);
                }
            if (t.Count == 0) return (double.NaN, double.NaN, perda);
            double osc = t.Count > 1 ? t.Zip(t.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            return (t.Average(), osc, perda);
        }

        // ------------------------------------------------------------------ Uso agora (painel com barras)
        public static void UsoAgora(Contexto c)
        {
            const string area = "Uso agora";
            // CPU: duas leituras com 1,5 s de intervalo, total e por programa
            var antes = new Dictionary<int, (string nome, TimeSpan cpu)>();
            int eu = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
                try { if (p.Id != eu) antes[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { } finally { p.Dispose(); }
            var t0 = Native.TemposCpu();
            var sw = Stopwatch.StartNew();
            Thread.Sleep(1500);
            var t1 = Native.TemposCpu();
            double seg = sw.Elapsed.TotalSeconds;
            var porNome = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
                try
                {
                    if (antes.TryGetValue(p.Id, out var a) && a.nome != "Idle")
                    {
                        double pct = (p.TotalProcessorTime - a.cpu).TotalSeconds / seg / Environment.ProcessorCount * 100;
                        porNome.TryGetValue(a.nome, out var acc);
                        porNome[a.nome] = acc + pct;
                    }
                }
                catch { }
                finally { p.Dispose(); }

            long dTot = t1.total - t0.total, dIdle = t1.idle - t0.idle;
            double cpu = dTot > 0 ? (1 - (double)dIdle / dTot) * 100 : 0;
            c.Medir("Processador", cpu, $"{cpu:0}% em uso");

            var pf = Native.Desempenho();
            double usada = (pf.PhysTotal - pf.PhysAvail) / GB, total = pf.PhysTotal / GB;
            c.Medir("Memória RAM", usada / total * 100, $"{usada:0.0} de {total:0.0} GB");
            if (usada / total >= 0.90)
            {
                // quem mais come RAM agora (fora o próprio programa)
                var pesados = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses())
                    try
                    {
                        if (p.Id == eu || p.ProcessName == "Memory Compression") continue;
                        pesados.TryGetValue(p.ProcessName, out var acc);
                        pesados[p.ProcessName] = acc + p.WorkingSet64 / GB;
                    }
                    catch { }
                    finally { p.Dispose(); }
                string quem = string.Join(", ", pesados.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key} {kv.Value:0.0} GB"));
                c.Add(area, Nivel.Problema, total <= 16.5 ? Impacto.Alto : Impacto.Medio, $"RAM física quase cheia: {usada:0.0} de {total:0.0} GB ({usada / total:P0})",
                    $"Quando a RAM enche, o Windows passa a guardar parte da memória no SSD (arquivo de paginação), que é muito mais lento: aparecem engasgos, principalmente ao trocar de mapa/herói ou abrir o Alt+Tab. Quem mais usa agora: {quem}.",
                    "Feche navegador, players de vídeo e launchers que não está usando antes de jogar, e tire da inicialização o que não precisa abrir sozinho." +
                    (total <= 16.5 ? " Se a placa-mãe tiver slots livres, 32 GB (2 × 16 GB) resolve de vez — confira no manual quanto ela aceita." : ""));
            }
            c.Medir("Memória confirmada", pf.CommitTotal / pf.CommitLimit * 100, $"{pf.CommitTotal / GB:0.0} de {pf.CommitLimit / GB:0.0} GB (limite = RAM + arquivo de paginação)");

            var d = c.Nvidia;
            if (d != null)
            {
                double u = N(d, "utilization.gpu"), mu = N(d, "memory.used"), mt = N(d, "memory.total"),
                       tp = N(d, "temperature.gpu"), dr = N(d, "power.draw"), li = N(d, "enforced.power.limit");
                if (!double.IsNaN(u)) c.Medir("Placa de vídeo", u, $"{u:0}% em uso");
                if (!double.IsNaN(mu) && mt > 0) c.Medir("Memória da placa (VRAM)", mu / mt * 100, $"{mu / 1024:0.0} de {mt / 1024:0.0} GB");
                if (!double.IsNaN(tp)) c.Medir("Temperatura da placa", tp / 90 * 100, $"{tp:0} °C (começa a segurar perto de 83–87 °C)");
                if (!double.IsNaN(dr) && li > 0) c.Medir("Energia da placa", dr / li * 100, $"{dr:0} de {li:0} W");
            }

            string sys = Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 3);
            var di = new DriveInfo(sys);
            if (di.IsReady)
            {
                double uC = (di.TotalSize - di.AvailableFreeSpace) / GB, tC = di.TotalSize / GB;
                c.Medir($"Disco {sys.TrimEnd('\\')}", uC / tC * 100, $"{uC:0} de {tC:0} GB ocupados");
            }

            var top = porNome.Where(kv => kv.Value >= 0.5).OrderByDescending(kv => kv.Value).Take(10).ToList();
            var a2 = c.Add(area, Nivel.Info, Impacto.Nenhum, "Quem está usando o processador agora",
                "Medido durante 1,5 segundo, com o OtimizaPC parado. 100% = todos os núcleos no máximo.");
            a2.Tabela = new List<string[]> { new[] { "Programa", "Processador" } };
            a2.Tabela.AddRange(top.Select(kv => new[] { kv.Key, $"{kv.Value:0.0}%" }));
            if (top.Count == 0) a2.Tabela.Add(new[] { "(nenhum programa acima de 0,5%)", "" });

            if (cpu >= 30)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Processador em {cpu:0}% durante a leitura",
                    "Se nenhum jogo estava aberto, o processador deveria ficar abaixo de 10–15%. Algo está consumindo em segundo plano (atualização, antivírus, minerador, aba de navegador). Se o jogo estava aberto, ignore.",
                    "Veja a tabela \"Quem está usando o processador agora\" e o Gerenciador de Tarefas (Ctrl + Shift + Esc), ordenando por CPU.");
        }
    }
}
