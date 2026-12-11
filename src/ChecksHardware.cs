using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace OtimizaPC
{
    /// <summary>Etapas que leem o hardware: sistema, RAM, discos, paginação, placa de vídeo, monitores.</summary>
    static partial class Checks
    {
        const double GB = 1024.0 * 1024 * 1024;
        const RegistryHive HKLM = RegistryHive.LocalMachine;
        const RegistryHive HKCU = RegistryHive.CurrentUser;

        // ------------------------------------------------------------------ Sistema
        public static void Sistema(Contexto c)
        {
            const string cv = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            int.TryParse(Reg.Str(HKLM, cv, "CurrentBuild"), out int build);
            string disp = Reg.Str(HKLM, cv, "DisplayVersion") ?? "";
            c.Fato("Windows", $"{(build >= 22000 ? "Windows 11" : "Windows 10")} {disp} (build {build})");

            foreach (var p in Wmi.Q("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                c.Fato("Processador", $"{Wmi.S(p, "Name").Trim()} — {p["NumberOfCores"]} núcleos / {p["NumberOfLogicalProcessors"]} threads");

            c.Notebook = Wmi.Q("SELECT Name FROM Win32_Battery").Count > 0;
            var cs = Wmi.Q("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
            if (cs != null)
                c.Fato("Computador", $"{Wmi.S(cs, "Manufacturer")} {Wmi.S(cs, "Model")}{(c.Notebook ? " (notebook)" : "")}");

            var up = TimeSpan.FromMilliseconds(Native.GetTickCount64());
            c.Fato("Ligado há", Fmt.Duracao(up));
            if (up.TotalDays >= 7)
                c.Add("Sistema", Nivel.Atencao, Impacto.Baixo, $"PC ligado há {(int)up.TotalDays} dias sem reiniciar",
                    "Com o tempo o Windows acumula memória presa e processos esquecidos.",
                    "Use \"Reiniciar\" (não \"Desligar\": com a inicialização rápida do Windows, desligar não limpa a memória).");

            if (c.Notebook)
                c.Add("Sistema", Nivel.Info, Impacto.Medio, "É um notebook",
                    "Na bateria, o Windows e o fabricante cortam bastante o desempenho da CPU e da placa de vídeo.",
                    "Jogue sempre com o carregador ligado.");
        }

        // ------------------------------------------------------------------ RAM
        public static void Ram(Contexto c)
        {
            const string area = "Memória RAM";
            var mods = Wmi.Q("SELECT Capacity, Speed, ConfiguredClockSpeed, DeviceLocator, Manufacturer, PartNumber, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            double total = mods.Sum(m => Wmi.D(m, "Capacity")) / GB;
            if (total <= 0) total = Native.Desempenho().PhysTotal / GB;
            c.RamGB = total;

            int tipo = mods.Select(m => (int)Wmi.D(m, "SMBIOSMemoryType")).FirstOrDefault();
            string tipoNome = tipo == 34 ? "DDR5" : tipo == 26 ? "DDR4" : tipo == 24 ? "DDR3" : "";
            int conf = mods.Select(m => (int)Wmi.D(m, "ConfiguredClockSpeed")).Where(v => v > 0).DefaultIfEmpty(0).Min();
            int nominal = mods.Select(m => (int)Wmi.D(m, "Speed")).DefaultIfEmpty(0).Max();
            string partes = string.Join(", ", mods.Select(m => Wmi.S(m, "PartNumber").Trim()).Where(s => s.Length > 0).Distinct());

            c.Fato(area, $"{total:0} GB {tipoNome} — {mods.Count} pente(s), rodando a {conf} MT/s" + (partes.Length > 0 ? $" ({partes})" : ""));

            if (mods.Count > 0)
            {
                var a = c.Add(area, Nivel.Info, Impacto.Nenhum, $"{mods.Count} pente(s) de memória");
                a.Tabela = new List<string[]> { new[] { "Slot", "Tamanho", "Fabricante", "Modelo", "Velocidade de fábrica", "Rodando a" } };
                foreach (var m in mods)
                    a.Tabela.Add(new[] { Wmi.S(m, "DeviceLocator"), Fmt.GB(Wmi.D(m, "Capacity") / GB),
                        Wmi.S(m, "Manufacturer").StartsWith("0x0000") ? "—" : Wmi.S(m, "Manufacturer"),
                        Wmi.S(m, "PartNumber").Trim(), $"{Wmi.D(m, "Speed")} MT/s", $"{Wmi.D(m, "ConfiguredClockSpeed")} MT/s" });
            }

            // canal único
            if (mods.Count == 1)
                c.Add(area, Nivel.Problema, c.Notebook ? Impacto.Medio : Impacto.Alto, "Só 1 pente de RAM (canal único / single channel)",
                    "Com um pente só, a memória trabalha com metade da banda. Em jogo isso costuma custar de 10% a 30% de FPS, principalmente nos mínimos (engasgos) e em jogos competitivos.",
                    c.Notebook ? "Ver se o notebook tem um segundo slot livre e colocar um pente igual ao que já tem."
                               : "Colocar um segundo pente IGUAL (mesma capacidade e velocidade) — vira dual channel.");

            // quantidade
            if (total < 12)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"Pouca RAM ({total:0} GB)",
                    "Jogos atuais com Discord e navegador abertos passam fácil de 8 GB; o Windows começa a jogar memória no disco e o jogo engasga.",
                    "O ideal hoje é 16 GB (2 × 8 GB) ou mais.");
            else if (total < 15)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"RAM no limite ({total:0} GB)",
                    "Dá para jogar, mas com navegador e Discord abertos fica apertado.",
                    "Feche o navegador ao jogar. Se for comprar, vá para 16 GB ou mais.");

            // XMP / EXPO: o modelo do pente costuma trazer a velocidade de fábrica (ex.: CMK16GX4M2B3200C16)
            int doModelo = 0;
            foreach (var m in mods)
                foreach (Match x in Regex.Matches(Wmi.S(m, "PartNumber"), @"(?<!\d)(2400|2666|2933|3000|3200|3466|3600|3733|3866|4000|4133|4266|4400|4800|5200|5600|6000|6200|6400|6600|6800|7200|7600|8000)(?!\d)"))
                    doModelo = Math.Max(doModelo, int.Parse(x.Value));
            int esperado = Math.Max(doModelo, nominal);

            if (conf > 0 && esperado > conf + 100)
                c.Add(area, Nivel.Problema, c.Notebook ? Impacto.Medio : Impacto.Alto, $"RAM rodando abaixo da velocidade: {conf} de {esperado} MT/s",
                    $"Os pentes são feitos para {esperado} MT/s, mas estão rodando a {conf}. Isso acontece quando o perfil XMP/EXPO está desligado na BIOS (vem assim de fábrica). É FPS de graça, principalmente nos mínimos.",
                    "Entrar na BIOS (tecla Del ou F2 ao ligar o PC) e ligar o XMP (Intel) ou EXPO/DOCP (AMD). É uma opção só: ligar, salvar e reiniciar. Isto não dá para fazer pelo Windows.");
            else if (!c.Notebook && conf > 0 && ((tipo == 26 && conf <= 2666) || (tipo == 34 && conf <= 4800)))
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"RAM a {conf} MT/s — conferir o XMP/EXPO",
                    "Essa é a velocidade \"de segurança\" que a placa-mãe usa quando o XMP/EXPO está desligado. Se os pentes forem de 3200/3600 (DDR4) ou 6000 (DDR5), está sobrando desempenho.",
                    $"Confira a etiqueta do pente ou pesquise o modelo ({(partes.Length > 0 ? partes : "ver no slot")}). Se for mais rápido, ligue o XMP/EXPO na BIOS.");
            else if (conf > 0)
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"RAM na velocidade certa ({conf} MT/s)");
        }

        // ------------------------------------------------------------------ Discos
        public static void Discos(Contexto c)
        {
            const string area = "Discos";
            var fis = new Dictionary<string, (string tipo, string nome)>();
            foreach (var d in Wmi.Q("SELECT DeviceId, FriendlyName, MediaType, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            {
                int mt = (int)Wmi.D(d, "MediaType"), bus = (int)Wmi.D(d, "BusType");
                string t = bus == 17 ? "SSD NVMe" : mt == 4 ? "SSD" : mt == 3 ? "HD" : bus == 7 ? "USB" : "?";
                fis[Wmi.S(d, "DeviceId")] = (t, Wmi.S(d, "FriendlyName"));
            }
            foreach (var p in Wmi.Q("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", @"root\Microsoft\Windows\Storage"))
            {
                object dl = p["DriveLetter"];
                if (dl == null) continue;
                char L = char.ToUpperInvariant(Convert.ToChar(dl));
                if (L < 'A' || L > 'Z') continue;
                if (fis.TryGetValue(Wmi.S(p, "DiskNumber"), out var f)) { c.TipoDisco[L] = f.tipo; c.NomeDisco[L] = f.nome; }
            }

            char sys = char.ToUpperInvariant(Environment.GetFolderPath(Environment.SpecialFolder.Windows)[0]);
            foreach (var di in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > GB))
            {
                char L = char.ToUpperInvariant(di.Name[0]);
                double livre = di.AvailableFreeSpace / GB, tot = di.TotalSize / GB;
                c.TipoDisco.TryGetValue(L, out string tipo);
                c.NomeDisco.TryGetValue(L, out string nome);
                string rotulo = tipo ?? "virtual (ex.: Google Drive) ou desconhecido";
                c.Fato($"Disco {L}:", $"{rotulo}{(string.IsNullOrEmpty(nome) ? "" : $" ({nome})")} — {Fmt.GB(livre)} livres de {Fmt.GB(tot)}");

                if (L == sys)
                {
                    c.LivreC = livre;
                    if (tipo == "HD")
                        c.Add(area, Nivel.Problema, Impacto.Alto, $"Windows instalado em HD ({L}:)",
                            "HD comum é dezenas de vezes mais lento que SSD para abrir programas e carregar o jogo. É a troca que mais muda a sensação do PC.",
                            "Comprar um SSD (NVMe se a placa-mãe tiver slot M.2) e instalar o Windows e os jogos nele.");
                    if (livre < 15 || livre / tot < 0.10)
                        c.Add(area, Nivel.Problema, Impacto.Medio, $"Pouco espaço no {L}: ({Fmt.GB(livre)} livres)",
                            "Com o disco do Windows quase cheio, atualizações falham, o arquivo de paginação não tem onde crescer e o SSD fica mais lento.",
                            "Deixe pelo menos 15–20% livre: Configurações → Sistema → Armazenamento → Recomendações de limpeza; mova jogos grandes para outro disco.");
                }
            }
        }

        // ------------------------------------------------------------------ Arquivo de paginação
        public static void Paginacao(Contexto c)
        {
            const string area = "Memória virtual (arquivo de paginação)";
            var pi = Native.Desempenho();
            double limite = pi.CommitLimit / GB, uso = pi.CommitTotal / GB, pico = pi.CommitPeak / GB;
            c.Fato("Memória confirmada", $"{uso:0.0} de {limite:0.0} GB agora (pico desde que ligou: {pico:0.0} GB)");

            var cs = Wmi.Q("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem").FirstOrDefault();
            bool auto = cs != null && Convert.ToBoolean(cs["AutomaticManagedPagefile"]);
            var sets = Wmi.Q("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting");
            var usos = Wmi.Q("SELECT Name, AllocatedBaseSize, PeakUsage FROM Win32_PageFileUsage");
            double alocado = usos.Sum(u => Wmi.D(u, "AllocatedBaseSize")) / 1024.0;
            bool gerenciado = auto || sets.Any(s => Wmi.D(s, "InitialSize") == 0);

            string desc = auto ? "automático (o Windows decide o tamanho)"
                : sets.Count == 0 ? "DESLIGADO"
                : string.Join(", ", sets.Select(s => Wmi.D(s, "InitialSize") == 0
                    ? $"{Wmi.S(s, "Name")} gerenciado pelo sistema"
                    : $"{Wmi.S(s, "Name")} fixo {Wmi.D(s, "InitialSize"):0}–{Wmi.D(s, "MaximumSize"):0} MB"));
            c.Fato("Arquivo de paginação", $"{desc} — tamanho atual {alocado:0.0} GB");

            int recMB = c.LivreC < 0 || c.LivreC >= 40 ? 16384 : 8192;
            string como = $"Win + R → digite sysdm.cpl → aba Avançado → Desempenho: Configurações → aba Avançado → Memória virtual: Alterar → " +
                          $"desmarque \"Gerenciar automaticamente\" → selecione o C: → Tamanho personalizado: inicial {recMB} e máximo {recMB} → Definir → OK → reinicie o PC.";
            const string porQue = "O limite de memória que os programas podem reservar é RAM + arquivo de paginação. Um jogo como o Overwatch reserva uns 12 GB sozinho. " +
                                  "Quando a soma de tudo encosta no limite, o Windows aumenta o arquivo NO MEIO DA PARTIDA: o sistema trava alguns segundos e o FPS despenca. " +
                                  "Com o arquivo fixo e grande, isso nunca acontece. Não deixa o PC mais lento — com RAM sobrando ele quase não é usado.";

            double pct = limite > 0 ? pico / limite : 0;
            if (!auto && sets.Count == 0 && usos.Count == 0)
                c.Add(area, Nivel.Problema, Impacto.Alto, "Arquivo de paginação DESLIGADO",
                    porQue + " Sem nenhum arquivo, quando a memória acaba o jogo simplesmente fecha (crash).", como);
            else if (pct >= 0.90)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"A memória já chegou a {pct:P0} do limite desde que o PC ligou ({pico:0.0} de {limite:0.0} GB)",
                    porQue, como);
            else if (gerenciado && alocado < 8)
                c.Add(area, Nivel.Atencao, Impacto.Alto, $"Arquivo de paginação no automático e pequeno ({alocado:0.0} GB) — limite de {limite:0.0} GB",
                    porQue, como);
            else if (!gerenciado && alocado < 7.9)
                c.Add(area, Nivel.Atencao, Impacto.Medio, $"Arquivo de paginação fixo, mas pequeno ({alocado:0.0} GB)", porQue, como);
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Arquivo de paginação com folga ({alocado:0.0} GB; limite {limite:0.0} GB)",
                    (gerenciado ? "Está no automático, mas já com tamanho bom. Fixar evita que ele mude de tamanho durante o jogo. " : "")
                    + (pico > c.RamGB ? $"Desde que ligou, o pico de memória reservada foi {pico:0.0} GB — mais que a RAM ({c.RamGB:0} GB). É o arquivo de paginação que segurou isso sem travar." : ""));

            foreach (var u in usos)
            {
                string nome = Wmi.S(u, "Name");
                if (nome.Length > 0 && c.TipoDisco.TryGetValue(char.ToUpperInvariant(nome[0]), out var t) && t == "HD")
                    c.Add(area, Nivel.Atencao, Impacto.Medio, $"Arquivo de paginação num HD ({nome})",
                        "Quando ele for usado, num HD comum o PC trava bem mais.", "Coloque o arquivo de paginação no SSD (mesma tela acima).");
            }

            c.Add(area, Nivel.Info, Impacto.Nenhum, "Leitura feita agora, com o que está aberto neste momento",
                "Com o jogo aberto o uso é bem maior. Para uma leitura mais fiel, rode o programa de novo com o jogo aberto (no menu, por exemplo).");
        }

        // ------------------------------------------------------------------ Placa de vídeo
        static readonly string[] GpuIgnorar = { "virtual", "parsec", "basic", "remote", "meta", "hyper-v", "citrix", "displaylink", "idd", "spacedesk", "miracast" };

        static bool Integrada(string nome)
        {
            string n = nome.ToLowerInvariant();
            return n.Contains("intel(r) uhd") || n.Contains("intel(r) hd") || n.Contains("iris") || n == "intel(r) graphics"
                || n.Contains("intel(r) arc(tm) graphics") || n.Contains("radeon(tm) graphics") || n.Contains("radeon graphics")
                || n.Contains("vega 3") || n.Contains("vega 6") || n.Contains("vega 7") || n.Contains("vega 8") || n.Contains("vega 10")
                || n.Contains("radeon(tm) 6") || n.Contains("radeon(tm) 7") || n.Contains("radeon(tm) 8");
        }

        public static void Gpu(Contexto c)
        {
            const string area = "Placa de vídeo";
            var reais = Wmi.Q("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController")
                .Where(v => { var n = Wmi.S(v, "Name").ToLowerInvariant(); return n.Length > 0 && !GpuIgnorar.Any(n.Contains); })
                .ToList();

            foreach (var v in reais)
            {
                string nome = Wmi.S(v, "Name"), ver = Wmi.S(v, "DriverVersion");
                double vram = VramGB(nome);
                bool integ = Integrada(nome);
                DateTime? data = null;
                try { data = ManagementDateTimeConverter.ToDateTime(Wmi.S(v, "DriverDate")); } catch { }

                string verAmigavel = ver;
                if (nome.IndexOf("nvidia", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string dig = ver.Replace(".", "");
                    if (dig.Length >= 5) { string u = dig.Substring(dig.Length - 5); verAmigavel = $"{u.Substring(0, 3)}.{u.Substring(3)}"; }
                }
                c.Fato(integ ? "Vídeo integrado" : "Placa de vídeo",
                    $"{nome}{(vram > 0 ? $" — {vram:0.#} GB" : "")} — driver {verAmigavel}{(data != null ? $" de {data:dd/MM/yyyy}" : "")}");

                if (!integ && (!c.TemDedicada || vram > c.VramGB)) { c.TemDedicada = true; c.GpuNome = nome; c.VramGB = vram; }
                if (string.IsNullOrEmpty(c.GpuNome)) { c.GpuNome = nome; c.VramGB = vram; }

                if (data != null)
                {
                    int dias = (int)(DateTime.Now - data.Value).TotalDays;
                    string onde = nome.IndexOf("nvidia", StringComparison.OrdinalIgnoreCase) >= 0 ? "pelo app da NVIDIA (ou nvidia.com/drivers)"
                        : nome.IndexOf("amd", StringComparison.OrdinalIgnoreCase) >= 0 || nome.IndexOf("radeon", StringComparison.OrdinalIgnoreCase) >= 0 ? "pelo AMD Software: Adrenalin (ou amd.com/support)"
                        : "pelo site do fabricante";
                    if (integ && c.TemDedicada) { }
                    else if (dias > 365)
                        c.Add(area, Nivel.Problema, Impacto.Medio, $"Driver de vídeo com mais de 1 ano ({nome}, {data:dd/MM/yyyy})",
                            "Driver novo traz correções e ganhos de desempenho nos jogos atuais.", $"Atualizar {onde}.");
                    else if (dias > 180)
                        c.Add(area, Nivel.Atencao, Impacto.Baixo, $"Driver de vídeo com {dias / 30} meses ({nome})",
                            "Não é urgente, mas jogos novos costumam pedir driver recente.", $"Atualizar {onde}.");
                    else
                        c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Driver de vídeo recente ({nome}, {data:dd/MM/yyyy})");
                }
            }

            if (reais.Count > 0 && !c.TemDedicada)
                c.Add(area, Nivel.Info, Impacto.Alto, "Sem placa de vídeo dedicada (só o vídeo integrado)",
                    "O vídeo integrado usa a própria RAM: aqui RAM em dual channel e com XMP fazem MUITA diferença no FPS.",
                    "Jogar em resolução/qualidade baixas; garantir 2 pentes de RAM.");
            if (c.Notebook && c.TemDedicada && reais.Any(v => Integrada(Wmi.S(v, "Name"))))
                c.Add(area, Nivel.Info, Impacto.Medio, "Notebook com duas placas de vídeo",
                    "O Windows às vezes abre o jogo na placa integrada, que é bem mais fraca.",
                    $"Configurações → Sistema → Tela → Gráficos → escolha o jogo → \"Alto desempenho\" ({c.GpuNome}).");
        }

        /// <summary>Win32_VideoController.AdapterRAM trava em 4 GB; o registro do driver tem o valor real.</summary>
        static double VramGB(string nome)
        {
            try
            {
                using (var k = Reg.Open(HKLM, @"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (k == null) return 0;
                    foreach (var sub in k.GetSubKeyNames())
                    {
                        try
                        {
                            using (var s = k.OpenSubKey(sub))
                            {
                                if (s == null || !string.Equals(s.GetValue("DriverDesc") as string, nome, StringComparison.OrdinalIgnoreCase)) continue;
                                object v = s.GetValue("HardwareInformation.qwMemorySize") ?? s.GetValue("HardwareInformation.MemorySize");
                                double bytes = v is long l ? l : v is int i ? (uint)i
                                    : v is byte[] b ? (b.Length >= 8 ? BitConverter.ToInt64(b, 0) : b.Length >= 4 ? BitConverter.ToUInt32(b, 0) : 0) : 0;
                                if (bytes > 0) return bytes / GB;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return 0;
        }

        // ------------------------------------------------------------------ Monitores
        public static void Monitores(Contexto c)
        {
            const string area = "Monitores";
            var dd = Native.NovoDD();
            int n = 0;
            for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++, dd = Native.NovoDD())
            {
                if ((dd.StateFlags & 0x1) == 0) continue; // não está ligado à área de trabalho
                var cur = Native.NovoDM();
                if (!Native.EnumDisplaySettings(dd.DeviceName, -1, ref cur)) continue;
                n++;
                bool principal = (dd.StateFlags & 0x4) != 0;

                int maxNaRes = 0, maxW = 0, maxH = 0;
                var m = Native.NovoDM();
                for (int j = 0; Native.EnumDisplaySettings(dd.DeviceName, j, ref m); j++, m = Native.NovoDM())
                {
                    if (m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight && m.dmDisplayFrequency > maxNaRes)
                        maxNaRes = m.dmDisplayFrequency;
                    if ((long)m.dmPelsWidth * m.dmPelsHeight > (long)maxW * maxH) { maxW = m.dmPelsWidth; maxH = m.dmPelsHeight; }
                }

                string nomeTela = $"Monitor {n}{(principal ? " (principal)" : "")}";
                c.Fato(nomeTela, $"{cur.dmPelsWidth}×{cur.dmPelsHeight} a {cur.dmDisplayFrequency} Hz — máximo nessa resolução: {maxNaRes} Hz — ligado em: {dd.DeviceString}");
                if (principal || c.HzPrincipal == 0) c.HzPrincipal = cur.dmDisplayFrequency;

                if (maxNaRes > cur.dmDisplayFrequency + 1)
                    c.Add(area, Nivel.Problema, Impacto.Alto, $"{nomeTela} está em {cur.dmDisplayFrequency} Hz, mas aguenta {maxNaRes} Hz",
                        $"O Windows muitas vezes deixa o monitor em 60 Hz mesmo ele sendo de 144/165/180 Hz. O jogo pode rodar a 300 FPS que você só VÊ {cur.dmDisplayFrequency} quadros por segundo.",
                        $"Configurações → Sistema → Tela → (escolha o monitor) → Tela avançada → Escolher uma taxa de atualização → {maxNaRes} Hz.");
                else if (cur.dmDisplayFrequency >= 100)
                    c.Add(area, Nivel.Ok, Impacto.Nenhum, $"{nomeTela} na taxa máxima ({cur.dmDisplayFrequency} Hz)");
                else
                    c.Add(area, Nivel.Info, Impacto.Baixo, $"{nomeTela} é de {cur.dmDisplayFrequency} Hz",
                        "Está no máximo que o Windows enxerga. Se o monitor for de 144 Hz ou mais e não aparecer a opção, o problema costuma ser o cabo (use DisplayPort ou HDMI 2.0+) ou a entrada.");

                if (c.TemDedicada && Integrada(dd.DeviceString ?? ""))
                    c.Add(area, Nivel.Problema, Impacto.Alto, $"{nomeTela} está ligado na placa-mãe, não na placa de vídeo",
                        $"O cabo está na saída de vídeo da placa-mãe ({dd.DeviceString}). Assim o jogo roda pior ou nem usa a {c.GpuNome}.",
                        "Passe o cabo do monitor para as saídas da placa de vídeo (as que ficam mais embaixo, na horizontal, atrás do gabinete).");

                if ((long)cur.dmPelsWidth * cur.dmPelsHeight < (long)maxW * maxH)
                    c.Add(area, Nivel.Info, Impacto.Nenhum, $"{nomeTela} não está na resolução máxima ({maxW}×{maxH})",
                        "Pode ser de propósito. Só vale conferir se a imagem estiver borrada.");
            }
        }
    }
}
