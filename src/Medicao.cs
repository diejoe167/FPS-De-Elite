using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OtimizaPC
{
    /// <summary>Um segundo da medição: de quando a quando, se o jogo estava na frente e o que o PC fazia.</summary>
    class Segundo { public long Ini, Fim; public bool Frente; public Amostra A; }

    /// <summary>Resultado de uma medição. Os campos públicos são o que vai para o arquivo .json.</summary>
    class Medicao
    {
        public string Versao, Jogo, Nota, Quando;
        public double Segundos, Fps, Fps1, Fps01, Mediana, PiorMs, TravadasMin, Antes;
        public int Quadros, Travadas, Pausas;
        public string Limite = "";                 // rótulo curto do que segura o FPS
        public List<string> Conclusoes = new List<string>();
        public List<string> Pc = new List<string>();
        public List<string> Medias = new List<string>();
        public List<double> FpsPorSegundo = new List<double>();
        public List<int> TravadasPorSegundo = new List<int>();

        public static string Pasta => Path.Combine(Ajustes.Pasta, "medicoes");

        // =====================================================================================
        // Cálculo
        // =====================================================================================
        /// <param name="limites">Limites de FPS conhecidos (opção do jogo, Hz dos monitores).</param>
        public static Medicao Calcular(string jogo, string nota, double antes, List<Quadros.Quadro> quadros, List<Segundo> seg, double freq, List<(double fps, string nome)> limites)
        {
            var m = new Medicao { Versao = Program.Versao, Jogo = jogo, Nota = nota, Antes = antes, Quando = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
            var ms = new List<double>(quadros.Count);
            var porSeg = new double[seg.Count];
            var nSeg = new int[seg.Count];
            var travSeg = new int[seg.Count];
            var janela = new Queue<double>();
            double somaMs = 0, ultimaTravada = double.NegativeInfinity;
            int s = 0, sAnterior = -1;

            for (int i = 0; i < quadros.Count; i++)
            {
                while (s < seg.Count && quadros[i].Qpc > seg[s].Fim) s++;
                if (s >= seg.Count) break;
                int aqui = quadros[i].Qpc >= seg[s].Ini && seg[s].Frente ? s : -1;
                bool vale = i > 0 && aqui >= 0 && sAnterior >= 0; // este quadro e o anterior com o jogo na frente
                sAnterior = aqui;
                if (!vale) { janela.Clear(); continue; }
                double d = (quadros[i].Qpc - quadros[i - 1].Qpc) / freq * 1000;
                if (d > 1500) { m.Pausas++; janela.Clear(); continue; } // tela de carregamento ou jogo parado

                if (janela.Count >= 20)
                {
                    var o = janela.ToArray();
                    Array.Sort(o);
                    double med = o[o.Length / 2];
                    if (d > Math.Max(med * 2.2, med + 8))
                    {
                        if (somaMs - ultimaTravada > 100) { m.Travadas++; travSeg[s]++; } // quadros ruins colados = uma travada só
                        ultimaTravada = somaMs + d;
                        m.PiorMs = Math.Max(m.PiorMs, d);
                    }
                }
                janela.Enqueue(d);
                if (janela.Count > 61) janela.Dequeue();
                ms.Add(d);
                somaMs += d;
                porSeg[s] += d;
                nSeg[s]++;
            }

            m.Quadros = ms.Count;
            m.Segundos = somaMs / 1000;
            if (ms.Count < 100)
            {
                m.Conclusoes.Add("Quase nenhum quadro foi medido com o jogo na tela. Meça por pelo menos 1 minuto, com o jogo na frente.");
                return m;
            }

            var ord = ms.ToArray();
            Array.Sort(ord);
            double Perc(double p) => ord[Math.Min(ord.Length - 1, (int)(ord.Length * p))];
            m.Mediana = Perc(0.5);
            m.Fps = ms.Count / m.Segundos;
            // "1% piores" = média dos piores quadros (o corte no percentil 99 escondia travadas raras, porém longas)
            double Piores(double parte) { int n = Math.Max(1, (int)(ord.Length * parte)); return 1000 / ord.Skip(ord.Length - n).Average(); }
            m.Fps1 = Piores(0.01);
            m.Fps01 = Piores(0.001);
            m.TravadasMin = m.Travadas / (m.Segundos / 60);
            for (int i = 0; i < seg.Count; i++)
                if (nSeg[i] > 0) { m.FpsPorSegundo.Add(Math.Round(nSeg[i] / (porSeg[i] / 1000), 1)); m.TravadasPorSegundo.Add(travSeg[i]); }

            m.Concluir(Enumerable.Range(0, seg.Count).Where(i => nSeg[i] > 0).Select(i => (seg[i].A, travSeg[i] > 0)).ToList(), Perc(0.1), Perc(0.9), limites);
            return m;
        }

        static double Meio(IEnumerable<double> v)
        {
            var o = v.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToArray();
            return o.Length == 0 ? double.NaN : o[o.Length / 2];
        }

        void Concluir(List<(Amostra a, bool travou)> l, double p10, double p90, List<(double fps, string nome)> limites)
        {
            var am = l.Select(x => x.a).ToList();
            double placa = Meio(am.Select(a => a.Placa)), tarefa = Meio(am.Select(a => a.ThreadJogo)), cpu = Meio(am.Select(a => a.Cpu));
            double energia = am.Count(a => a.PorEnergia) / (double)am.Count, calor = am.Count(a => a.PorCalor) / (double)am.Count;
            double fpsTipico = 1000 / Mediana;
            string N0(double v) => double.IsNaN(v) ? "não medido" : $"{v:0}%";

            Medias.Add($"placa de vídeo {N0(placa)}" + (double.IsNaN(Meio(am.Select(a => a.Watts))) ? "" : $" ({Meio(am.Select(a => a.Watts)):0} W, {Meio(am.Select(a => a.Temp)):0} °C, {Meio(am.Select(a => a.VramGB)):0.0} GB de vídeo)"));
            Medias.Add($"processador {N0(cpu)} · tarefa mais pesada do jogo {N0(tarefa)} de um núcleo");
            if (am.Any(a => !double.IsNaN(a.MemGB))) Medias.Add($"memória do jogo {am.Max(a => a.JogoMemGB):0.0} GB · total no pior momento {am.Max(a => a.MemGB):0.0} GB ({am.Max(a => a.MemPct):0}% do limite)");

            // ---------- 1. comparação com o que era antes
            if (Antes > 0)
            {
                double dif = (Fps / Antes - 1) * 100, extra = 1000 / Fps - 1000 / Antes;
                Conclusoes.Add(Math.Abs(dif) < 5
                    ? $"FPS praticamente igual ao de antes ({Antes:0} → {Fps:0})."
                    : $"FPS {(dif < 0 ? "caiu" : "subiu")} {Math.Abs(dif):0}%: de {Antes:0} para {Fps:0}. Cada quadro leva {Math.Abs(extra):0.0} ms a {(extra > 0 ? "mais" : "menos")}.");
            }

            // ---------- 2. o que segura o FPS o tempo todo
            var lim = limites.FirstOrDefault(x => x.fps > 0 && Math.Abs(fpsTipico - x.fps) / x.fps < 0.025);
            if (lim.fps > 0 && p90 < Mediana * 1.2 && p10 > Mediana * 0.8 && !(placa >= 95))
            {
                Limite = "limite de FPS";
                Conclusoes.Add($"O FPS está parado num LIMITE: {lim.nome}. O PC ainda tem folga; só passa disso mudando esse limite.");
            }
            else if (placa >= 92)
            {
                Limite = "placa de vídeo";
                Conclusoes.Add($"Quem segura o FPS é a PLACA DE VÍDEO ({placa:0}% em uso)" +
                    (calor >= 0.2 ? ", e ela está reduzindo a velocidade por CALOR. Limpe a poeira e confira as ventoinhas."
                    : energia >= 0.5 ? ", trabalhando no limite de energia dela. Baixar a escala de renderização e os efeitos deve ajudar."
                    : ". Baixar a escala de renderização e os efeitos deve ajudar."));
            }
            else if (cpu >= 90)
            {
                Limite = "processador cheio";
                Conclusoes.Add($"Quem segura o FPS é o PROCESSADOR, quase todo ocupado ({cpu:0}%). Feche os outros programas antes de jogar.");
            }
            else if (tarefa >= 85)
            {
                Limite = "1 núcleo no máximo";
                Conclusoes.Add($"Quem segura o FPS parece ser o PROCESSADOR: uma única tarefa do jogo ocupa {tarefa:0}% de um núcleo, e a placa de vídeo espera ({N0(placa)}). Baixar os gráficos ajuda pouco. Se antes rodava bem neste mesmo PC, o jogo ficou mais pesado para o processador.");
            }
            else if (double.IsNaN(placa) || double.IsNaN(tarefa))
            {
                Limite = "não deu para saber";
                Conclusoes.Add("Este PC não informou o uso da placa de vídeo ou do processador, então não dá para dizer quem segura o FPS.");
            }
            else if (placa >= 85)
            {
                Limite = "placa de vídeo?";
                Conclusoes.Add($"A placa de vídeo está perto do máximo ({placa:0}%) e provavelmente é ela que segura o FPS. Para confirmar, baixe a escala de renderização e meça de novo: se o FPS subir, era ela.");
            }
            else
            {
                Limite = "o próprio jogo?";
                Conclusoes.Add($"Nem a placa de vídeo ({N0(placa)}) nem o processador ({N0(cpu)}; tarefa mais pesada {N0(tarefa)}) estão no máximo. O jogo está esperando alguma coisa: aponta mais para o próprio jogo, o driver ou um limite de FPS que eu não conheço do que para falta de PC.");
            }

            // ---------- 3. com o que as travadas coincidem (só vale se for bem mais comum do que nos segundos lisos)
            var ruins = l.Where(x => x.travou).Select(x => x.a).ToList();
            var bons = l.Where(x => !x.travou).Select(x => x.a).ToList();
            if (Travadas == 0) Conclusoes.Add("Nenhuma travada nesta medição.");
            else
            {
                Conclusoes.Add($"{Travadas} travada(s), {TravadasMin:0.0} por minuto. A pior segurou a tela por {PiorMs:0} ms.");
                var pistas = new List<string>();
                void Pista(Func<Amostra, bool> f, Func<List<Amostra>, string> texto)
                {
                    var sim = ruins.Where(f).ToList();
                    double r = sim.Count / (double)ruins.Count, b = bons.Count == 0 ? 0 : bons.Count(f) / (double)bons.Count;
                    if (ruins.Count >= 3 && r >= 0.3 && r >= b * 2) pistas.Add($"{texto(sim)} (em {r:0%} dos segundos com travada e em {b:0%} dos lisos)");
                }
                string Quem(IEnumerable<string> n) => n.Where(x => x != null).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "?";
                Pista(a => a.MemPct >= 95, x => $"memória no limite; fora o jogo, quem mais usava era {Quem(x.Select(a => a.OutroMem))}");
                Pista(a => a.Paginas >= 100, x => "Windows buscando memória no disco");
                Pista(a => a.DiscoMs >= 40, x => "disco demorando para responder");
                Pista(a => a.Cpu >= 90, x => "processador inteiro ocupado");
                Pista(a => a.OutroCpuPct >= 12, x => $"outro programa pesando no processador: {Quem(x.Where(a => a.OutroCpuPct >= 12).Select(a => a.OutroCpu))}");
                Pista(a => a.PorCalor, x => "placa de vídeo reduzindo a velocidade por calor");
                if (ruins.Count < 3) Conclusoes.Add("Foram poucas travadas para procurar uma causa. Meça por mais tempo.");
                else if (pistas.Count > 0) Conclusoes.Add("As travadas coincidem com: " + string.Join("; ", pistas) + ". É uma pista, não uma prova.");
                else Conclusoes.Add("As travadas não coincidem com nada que eu meço no PC (memória, disco, processador, outros programas, calor). Aponta mais para o jogo ou o driver.");
            }

            // ---------- 4. avisos que valem por si
            double pico = am.Max(a => a.MemPct);
            if (pico >= 90)
            {
                var p = am.OrderByDescending(a => a.MemPct).First();
                Conclusoes.Add($"⚠ A memória chegou a {pico:0}% do limite. Fora o jogo, quem mais usava era {p.OutroMem} ({p.OutroMemGB:0.0} GB). Feche-o antes de jogar.");
            }
        }

        // =====================================================================================
        // Contexto do PC e do jogo
        // =====================================================================================
        public static Dictionary<string, string> LerOverwatch()
        {
            var cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Overwatch", "Settings", "Settings_v0.ini");
                foreach (var l in File.ReadAllLines(ini))
                {
                    var x = Regex.Match(l, "^\\s*(\\w+)\\s*=\\s*\"?([^\"]*)\"?\\s*$");
                    if (x.Success) cfg[x.Groups[1].Value] = x.Groups[2].Value;
                }
            }
            catch { }
            return cfg;
        }

        static bool EhOverwatch(string jogo) => string.Equals(jogo, "Overwatch", StringComparison.OrdinalIgnoreCase);

        public static List<(double fps, string nome)> Limites(string jogo)
        {
            var l = new List<(double, string)>();
            if (EhOverwatch(jogo) && LerOverwatch().TryGetValue("FrameRateCap", out var c) && double.TryParse(c, NumberStyles.Any, CultureInfo.InvariantCulture, out double cap) && cap > 0)
                l.Add((cap, $"limite de {cap:0} FPS nas opções do jogo"));
            var dd = Native.NovoDD();
            for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++)
            {
                var dm = Native.NovoDM();
                if ((dd.StateFlags & 1) != 0 && Native.EnumDisplaySettings(dd.DeviceName, -1, ref dm) && dm.dmDisplayFrequency > 1)
                    l.Add((dm.dmDisplayFrequency, $"{dm.dmDisplayFrequency} FPS, o mesmo que os Hz do monitor (V-Sync, ou um limite igual no jogo ou no painel da placa)"));
                dd = Native.NovoDD();
            }
            return l;
        }

        /// <summary>Peças e versões que ajudam a comparar com os amigos. Não inclui nome do PC nem do usuário.</summary>
        public static List<string> LerPc(string jogo)
        {
            var l = new List<string>();
            void Tentar(Action a) { try { a(); } catch { } }
            Tentar(() => l.Add("Processador: " + Wmi.S(Wmi.Q("SELECT Name FROM Win32_Processor")[0], "Name").Trim()));
            Tentar(() =>
            {
                foreach (var g in Wmi.Q("SELECT Name, DriverVersion, PNPDeviceID FROM Win32_VideoController"))
                {
                    if (!(Wmi.S(g, "PNPDeviceID") ?? "").StartsWith("PCI", StringComparison.OrdinalIgnoreCase)) continue;
                    string nome = Wmi.S(g, "Name"), v = Wmi.S(g, "DriverVersion") ?? "";
                    string d = v.Replace(".", "");
                    if (nome.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 && d.Length >= 5) v = d.Substring(d.Length - 5).Insert(3, ".");
                    l.Add($"Placa de vídeo: {nome} (driver {v})");
                }
            });
            Tentar(() => l.Add($"Memória: {Native.Desempenho().PhysTotal / 1073741824.0:0} GB"));
            Tentar(() =>
            {
                const string k = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                l.Add($"Windows: {(Win.Onze ? "11" : "10")} {Reg.Str(RegistryHive.LocalMachine, k, "DisplayVersion")} (compilação {Reg.Str(RegistryHive.LocalMachine, k, "CurrentBuild")}.{Reg.Int(RegistryHive.LocalMachine, k, "UBR")})");
            });
            if (EhOverwatch(jogo))
            {
                var c = LerOverwatch();
                string G(string k) => c.TryGetValue(k, out var v) ? v.Split('.')[0] : "?";
                if (c.Count > 0) l.Add($"Overwatch: {G("FullScreenWidth")}×{G("FullScreenHeight")}, limite {G("FrameRateCap")} FPS, predefinição gráfica nº {G("GFXPresetLevel")}, textura nº {G("TextureDetail")}, Reflex nº {G("ReflexMode")}");
            }
            return l;
        }

        // =====================================================================================
        // Texto e arquivos
        // =====================================================================================
        /// <summary>Texto para colar no grupo.</summary>
        public string Resumo()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{Program.Nome} {Versao} — medição de {Jogo}" + (string.IsNullOrWhiteSpace(Nota) ? "" : $" ({Nota})"));
            sb.AppendLine($"{Quando} · {TimeSpan.FromSeconds(Segundos):hh\\:mm\\:ss} de jogo");
            sb.AppendLine();
            sb.AppendLine($"FPS médio {Fps:0} · 1% piores {Fps1:0} · 0,1% piores {Fps01:0} · travadas {TravadasMin:0.0}/min");
            foreach (var m in Medias) sb.AppendLine("• " + m);
            sb.AppendLine();
            foreach (var c in Conclusoes) sb.AppendLine("→ " + c);
            if (Pc.Count > 0) sb.AppendLine();
            foreach (var p in Pc) sb.AppendLine(p);
            return sb.ToString().TrimEnd();
        }

        public static string Comparar(Medicao a, Medicao b)
        {
            if (string.CompareOrdinal(a.Quando, b.Quando) > 0) { var t = a; a = b; b = t; }
            string Nome(Medicao m) => $"{m.Quando.Substring(5, 11)}{(string.IsNullOrWhiteSpace(m.Nota) ? "" : $" ({m.Nota})")}";
            string Linha(string rot, double x, double y, string f, bool maiorMelhor)
            {
                double p = x > 0 ? (y / x - 1) * 100 : 0;
                string v = Math.Abs(p) < 5 ? "igual" : (p > 0) == maiorMelhor ? "melhorou" : "piorou";
                return $"{rot}: {x.ToString(f)} → {y.ToString(f)} ({(x > 0 ? $"{p:+0;-0;0}%, " : "")}{(x > 0 ? v : y > 0 ? "piorou" : "igual")})";
            }
            return $"COMPARAÇÃO\r\nAntes:  {Nome(a)}\r\nDepois: {Nome(b)}\r\n\r\n" + string.Join("\r\n",
                Linha("FPS médio", a.Fps, b.Fps, "0", true), Linha("1% piores", a.Fps1, b.Fps1, "0", true),
                Linha("Travadas por minuto", a.TravadasMin, b.TravadasMin, "0.0", false), $"Quem segura o FPS: {a.Limite} → {b.Limite}") +
                (a.Jogo != b.Jogo ? "\r\n\r\n⚠ São jogos diferentes." : "\r\n\r\nUma partida varia da outra: confie mais se o resultado se repetir em 2 ou 3 medições.");
        }

        /// <summary>Grava o resultado (.json), o resumo (.txt) e cada quadro em ms (.csv).</summary>
        public string Salvar(List<Quadros.Quadro> quadros, List<Segundo> seg, double freq)
        {
            Directory.CreateDirectory(Pasta);
            string b = Path.Combine(Pasta, "medicao_" + Quando.Replace(":", "-").Replace(" ", "_"));
            File.WriteAllText(b + ".json", new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(this), Encoding.UTF8);
            File.WriteAllText(b + ".txt", Resumo().Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
            var ic = CultureInfo.InvariantCulture;
            if (quadros.Count > 1)
                using (var w = new StreamWriter(b + "_quadros.csv", false))
                {
                    w.WriteLine("segundo,ms");
                    for (int i = 1; i < quadros.Count; i++)
                        w.WriteLine(((quadros[i].Qpc - quadros[0].Qpc) / freq).ToString("0.0000", ic) + "," + ((quadros[i].Qpc - quadros[i - 1].Qpc) / freq * 1000).ToString("0.000", ic));
                }
            if (quadros.Count > 0)
                using (var w = new StreamWriter(b + "_pc.csv", false, new UTF8Encoding(true)))
                {
                    w.WriteLine("segundo,na_frente,placa,tarefa_jogo,cpu,mem_pct,mem_gb,jogo_gb,ram_livre_gb,paginas_s,disco_ms,watts,temp,vram_gb,por_energia,por_calor,outro_cpu,outro_cpu_pct,outro_mem,outro_mem_gb");
                    foreach (var s in seg)
                    {
                        var a = s.A;
                        string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.##", ic);
                        w.WriteLine(string.Join(",", F((s.Fim - quadros[0].Qpc) / freq), s.Frente ? "1" : "0", F(a.Placa), F(a.ThreadJogo), F(a.Cpu), F(a.MemPct), F(a.MemGB), F(a.JogoMemGB), F(a.RamLivreGB),
                            F(a.Paginas), F(a.DiscoMs), F(a.Watts), F(a.Temp), F(a.VramGB), a.PorEnergia ? "1" : "0", a.PorCalor ? "1" : "0", a.OutroCpu, F(a.OutroCpuPct), a.OutroMem, F(a.OutroMemGB)));
                    }
                }
            return b;
        }

        public static List<Medicao> Carregar()
        {
            var l = new List<Medicao>();
            if (!Directory.Exists(Pasta)) return l;
            foreach (var f in Directory.GetFiles(Pasta, "medicao_*.json"))
                try { l.Add(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Medicao>(File.ReadAllText(f, Encoding.UTF8))); } catch { }
            return l.Where(m => m?.Quando != null).OrderByDescending(m => m.Quando, StringComparer.Ordinal).ToList();
        }
    }
}
