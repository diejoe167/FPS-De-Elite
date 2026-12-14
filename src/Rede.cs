using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace OtimizaPC
{
    /// <summary>Ajustes do grupo "Rede": economia de energia da placa e faixa de portas do Windows.</summary>
    static partial class Ajustes
    {
        /// <summary>Opções de economia de energia que fazem a placa "cochilar" ou baixar a velocidade (Realtek, Intel, adaptadores USB).</summary>
        static readonly (string chave, string nome)[] EconomiaPlaca =
        {
            ("*EEE", "Energia Eficiente Ethernet"), ("AdvancedEEE", "Advanced EEE"), ("EnableGreenEthernet", "Ethernet Verde"),
            ("GigaLite", "Gigabit Lite"), ("PowerSavingMode", "Power Saving Mode"), ("*SelectiveSuspend", "Suspensão seletiva (USB)"),
        };

        static void Rede(List<Ajuste> l)
        {
            const string g = "Rede";

            // ---------- placa de rede com cabo que está em uso
            var placas = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                         && !Regex.IsMatch(n.Description, "Tailscale|VPN|Virtual|Hyper-V|VMware|VirtualBox|TAP|WireGuard|Loopback|Parsec|ZeroTier|Hamachi", RegexOptions.IgnoreCase))
                .ToList();
            foreach (var placa in placas)
            {
                string nome = placa.Name;
                List<(string chave, string nome, string valor)> Ler() =>
                    Wmi.Q($"SELECT RegistryKeyword, RegistryValue, ValidRegistryValues FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE Name='{nome.Replace("'", "''")}'", @"root\StandardCimv2")
                        .Select(o => (k: Wmi.S(o, "RegistryKeyword"), v: (o["RegistryValue"] as string[])?.FirstOrDefault() ?? "", ok: (o["ValidRegistryValues"] as string[]) ?? new string[0]))
                        .Where(x => x.ok.Contains("0") && EconomiaPlaca.Any(e => e.chave.Equals(x.k, StringComparison.OrdinalIgnoreCase)))
                        .Select(x => (x.k, EconomiaPlaca.First(e => e.chave.Equals(x.k, StringComparison.OrdinalIgnoreCase)).nome, x.v))
                        .ToList();
                var achadas = Ler();
                if (achadas.Count == 0) continue;
                var ligadasAgora = achadas.Where(x => x.valor != "0").Select(x => x.nome).ToList();

                var a = Novo(l, "rede-energia:" + nome, g, $"Placa de rede ({nome}): desligar a economia de energia",
                    "Opções como \"Energia Eficiente Ethernet\", \"Ethernet Verde\" e \"Gigabit Lite\" fazem a placa cochilar ou baixar a velocidade para gastar menos luz. " +
                    "Em PC de mesa isso não economiza quase nada e é causa conhecida de quedas rápidas de conexão. " +
                    (ligadasAgora.Count > 0 ? "Ligadas agora: " + string.Join(", ", ligadasAgora) + ". " : "") +
                    "Ao aplicar, a internet pisca por uns 5 segundos (não aplique no meio de uma partida).");
                a.Alvo = "desligada";
                a.Admin = true;
                a.LerAtual = () =>
                {
                    int n = Ler().Count(x => x.valor != "0");
                    return n == 0 ? "desligada" : $"ligada ({n} opç{(n == 1 ? "ão" : "ões")})";
                };
                a.Precisa = ligadasAgora.Count > 0;
                a.Marcado = true;
                a.Salvar = () => string.Join(",", Ler().Select(x => x.chave + "=" + x.valor));
                a.Aplicar = () => GravarPlaca(nome, Ler().Where(x => x.valor != "0").Select(x => (x.chave, "0")));
                a.Restaurar = s => GravarPlaca(nome, (s ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Split('=')).Where(p => p.Length == 2).Select(p => (p[0], p[1])));
            }

            // ---------- faixa de portas dinâmicas (o Windows avisa quando acabam: eventos Tcpip 4231/4266)
            int quedas = PortasEsgotadas(30);
            var (_, numUdp) = FaixaPortas("ipv4", "udp");
            if (numUdp > 0)
            {
                var b = Novo(l, "rede-portas", g, "Dobrar a faixa de portas de rede (16 mil → 32 mil)",
                    (quedas > 0
                        ? $"Nos últimos 30 dias o Windows avisou {quedas} vez(es) que as portas de rede ACABARAM. Quando isso acontece nenhum programa consegue abrir conexão nova — inclusive o Overwatch (que usa UDP), e a partida cai. "
                        : "O Windows reserva 16 mil portas para os programas abrirem conexões. ") +
                    "Com 32 mil sobra folga mesmo quando algum programa exagera. O Registrador de quedas mostra QUEM está gastando as portas.");
                b.Alvo = "32768 portas";
                b.Admin = true;
                b.LerAtual = () => $"{FaixaPortas("ipv4", "udp").num} portas";
                b.Precisa = quedas > 0 && numUdp < 32768;
                b.Marcado = b.Precisa;
                string[] combos = { "ipv4 udp", "ipv4 tcp", "ipv6 udp", "ipv6 tcp" };
                b.Salvar = () => string.Join(",", combos.Select(c => { var p = c.Split(' '); var f = FaixaPortas(p[0], p[1]); return $"{f.ini}:{f.num}"; }));
                b.Aplicar = () => { foreach (var c in combos) MudarPortas(c, 32768, 32768); };
                b.Restaurar = s =>
                {
                    var p = (s ?? "").Split(',');
                    for (int i = 0; i < combos.Length && i < p.Length; i++)
                    {
                        var x = p[i].Split(':');
                        if (x.Length == 2 && int.TryParse(x[0], out int ini) && int.TryParse(x[1], out int num) && num > 0) MudarPortas(combos[i], ini, num);
                    }
                };
            }
        }

        static void GravarPlaca(string placa, IEnumerable<(string chave, string valor)> mudar)
        {
            var l = mudar.ToList();
            if (l.Count == 0) return;
            string n = placa.Replace("'", "''");
            string cmd = string.Join("; ", l.Select(x => $"Set-NetAdapterAdvancedProperty -Name '{n}' -RegistryKeyword '{x.chave.Replace("'", "''")}' -RegistryValue '{x.valor}' -NoRestart -ErrorAction Stop"))
                         + $"; Restart-NetAdapter -Name '{n}' -Confirm:$false -ErrorAction Stop";
            var (cod, saida) = Executar("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + cmd.Replace("\"", "\\\"") + "\"");
            if (cod != 0) throw new Exception("a placa não aceitou: " + saida.Trim().Split('\n').FirstOrDefault());
        }

        /// <summary>Quantas vezes o Windows avisou que acabaram as portas (TCP 4231 / UDP 4266) nos últimos N dias.</summary>
        public static int PortasEsgotadas(int dias)
        {
            try
            {
                long ms = (long)TimeSpan.FromDays(dias).TotalMilliseconds;
                var q = new EventLogQuery("System", PathType.LogName,
                    $"*[System[Provider[@Name='Tcpip'] and (EventID=4231 or EventID=4266) and TimeCreated[timediff(@SystemTime) <= {ms}]]]");
                int n = 0;
                using (var r = new EventLogReader(q))
                    for (var e = r.ReadEvent(); e != null; e = r.ReadEvent()) { n++; e.Dispose(); }
                return n;
            }
            catch { return 0; }
        }

        static (int ini, int num) FaixaPortas(string ip, string proto)
        {
            try
            {
                var (_, s) = Executar("netsh.exe", $"int {ip} show dynamicport {proto}");
                var m = Regex.Matches(s, @":\s*(\d+)");
                if (m.Count >= 2) return (int.Parse(m[0].Groups[1].Value), int.Parse(m[1].Groups[1].Value));
            }
            catch { }
            return (0, 0);
        }

        static void MudarPortas(string combo, int ini, int num)
        {
            var p = combo.Split(' ');
            var (cod, s) = Executar("netsh.exe", $"int {p[0]} set dynamicport {p[1]} start={ini} num={num}");
            if (cod != 0) throw new Exception($"netsh recusou ({p[0]} {p[1]}): {s.Trim()}");
        }
    }
}
