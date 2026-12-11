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

            c.Add(area, Nivel.Info, Impacto.Nenhum, "Temperatura e uso medidos agora, fora do jogo",
                "Para ver como a placa se comporta jogando, rode o programa de novo com o jogo aberto (no menu ou num treino).");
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
            foreach (var p in Process.GetProcesses())
                try { antes[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { } finally { p.Dispose(); }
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
