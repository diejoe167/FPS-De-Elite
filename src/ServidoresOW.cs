using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>
    /// Escolher o servidor do Overwatch: as regiões NÃO marcadas são bloqueadas no Firewall do Windows,
    /// só para o Overwatch.exe (o resto do PC não é afetado). Mesmo princípio do dropship (github.com/stowmyy/dropship);
    /// a lista de faixas de IP por região vem do projeto dele (ips.json), que é atualizada quando a Blizzard muda servidores.
    /// </summary>
    static class ServidoresOW
    {
        public const string UrlLista = "https://stowmyy.github.io/dropship/ips.json";
        const string Grupo = "FPS De Elite - servidores Overwatch";
        const string Prefixo = "FPS De Elite - bloqueio OW: ";
        static string ArqCache => Path.Combine(Ajustes.Pasta, "servidores_ow.json");
        static string ArqExes => Path.Combine(Ajustes.Pasta, "overwatch_exes.txt");

        public class Regiao
        {
            public string Titulo, Token, Bloco, Ping;
            public string Nome => Traduzir(Titulo);
            public long? Ms;
        }

        static readonly (string de, string para)[] Nomes =
        {
            ("brazil", "Brasil (São Paulo)"), ("netherlands", "Europa (Holanda)"), ("finland", "Europa (Finlândia)"),
            ("saudi", "Oriente Médio (Arábia Saudita)"), ("singapore", "Ásia (Singapura)"), ("japan", "Ásia (Japão)"),
            ("taiwan", "Ásia (Taiwan)"), ("korea", "Ásia (Coreia)"), ("australia", "Austrália"),
            ("usa - east", "EUA Leste"), ("usa - central", "EUA Central"), ("usa - southwest", "EUA Sudoeste (Las Vegas)"),
            ("usa - west", "EUA Oeste"), ("chile", "Chile"), ("mexico", "México"),
        };
        static string Traduzir(string t)
        {
            var n = Nomes.FirstOrDefault(x => t.StartsWith(x.de, StringComparison.OrdinalIgnoreCase));
            return n.para ?? t;
        }

        /// <summary>Baixa a lista (ou usa a última baixada).</summary>
        public static List<Regiao> Carregar(out string origem)
        {
            string json = null;
            origem = "internet";
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
                using (var w = new WebClient { Encoding = Encoding.UTF8 })
                {
                    w.Headers.Add("User-Agent", "FPS-De-Elite");
                    json = w.DownloadString(UrlLista);
                }
                Directory.CreateDirectory(Ajustes.Pasta);
                File.WriteAllText(ArqCache, json, Encoding.UTF8);
            }
            catch
            {
                origem = "cópia salva";
                if (File.Exists(ArqCache)) json = File.ReadAllText(ArqCache, Encoding.UTF8);
            }
            if (json == null) { origem = null; return new List<Regiao>(); }
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var srv = (Dictionary<string, object>)d["servers"];
            return ((System.Collections.ArrayList)srv["overwatch"]).Cast<Dictionary<string, object>>()
                .Select(r => new Regiao { Titulo = (string)r["title"], Token = (string)r["token"], Bloco = (string)r["block"], Ping = r.ContainsKey("ping") ? (string)r["ping"] : null })
                .Where(r => !string.IsNullOrWhiteSpace(r.Bloco))
                .OrderBy(r => r.Nome.StartsWith("Brasil") ? 0 : r.Nome.StartsWith("EUA") ? 1 : 2).ThenBy(r => r.Nome)
                .ToList();
        }

        /// <summary>Onde está o Overwatch.exe (pode haver mais de um: Battle.net e Steam).</summary>
        public static List<string> AcharExes()
        {
            var l = new List<string>();
            try
            {
                var c = new Contexto();
                try { Checks.Jogos(c); } catch { }
                var a = Ajustes.AcharOverwatch(c);
                if (a != null) l.Add(a);
            }
            catch { }
            foreach (var p in Process.GetProcessesByName("Overwatch")) try { l.Add(p.MainModule.FileName); } catch { }
            // caminhos que o dropship já conhece
            try
            {
                var ron = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dropship", "data", "app.ron");
                if (File.Exists(ron))
                    foreach (Match m in Regex.Matches(File.ReadAllText(ron), @"[A-Za-z]:\\[^""]*?overwatch\.exe", RegexOptions.IgnoreCase))
                        l.Add(Regex.Replace(m.Value, @"\\+", @"\"));
            }
            catch { }
            foreach (var d in new[] { "C", "D", "E", "F" })
                foreach (var p in new[] { @":\Program Files (x86)\Overwatch\_retail_\Overwatch.exe", @":\Overwatch\_retail_\Overwatch.exe", @":\SteamLibrary\steamapps\common\Overwatch\Overwatch.exe", @":\Program Files (x86)\Steam\steamapps\common\Overwatch\Overwatch.exe" })
                    l.Add(d + p);
            if (File.Exists(ArqExes)) l.AddRange(File.ReadAllLines(ArqExes));
            return l.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void LembrarExe(string exe)
        {
            Directory.CreateDirectory(Ajustes.Pasta);
            File.AppendAllLines(ArqExes, new[] { exe });
        }

        static dynamic Politica() => Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));

        /// <summary>Tokens das regiões bloqueadas hoje (lê as regras do firewall; não precisa de administrador).</summary>
        public static HashSet<string> Bloqueadas()
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic r in Politica().Rules)
            {
                string g = r.Grouping, n = r.Name;
                if (g == Grupo && n != null && n.StartsWith(Prefixo)) h.Add(n.Substring(Prefixo.Length).Split(' ')[0]);
            }
            return h;
        }

        /// <summary>Apaga todas as regras do programa e cria de novo para as regiões bloqueadas.</summary>
        public static void Aplicar(IEnumerable<Regiao> bloquear, List<string> exes)
        {
            var pol = Politica();
            var nomes = new List<string>();
            foreach (dynamic r in pol.Rules) if ((string)r.Grouping == Grupo) nomes.Add((string)r.Name);
            foreach (var n in nomes.Distinct()) pol.Rules.Remove(n); // Remove tira todas com esse nome
            foreach (var reg in bloquear)
                foreach (var exe in exes)
                    foreach (int dir in new[] { 2, 1 }) // 2 = saída, 1 = entrada
                    {
                        dynamic r = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                        r.Name = $"{Prefixo}{reg.Token} ({reg.Titulo})";
                        r.Description = "Criada pelo FPS De Elite (escolher servidor do Overwatch). Para tirar: FPS De Elite → Servidor do Overwatch → Liberar todos.";
                        r.Grouping = Grupo;
                        r.ApplicationName = exe;
                        r.Protocol = 256; // qualquer
                        r.RemoteAddresses = reg.Bloco.Replace(" ", "");
                        r.Direction = dir;
                        r.Action = 0; // bloquear
                        r.Profiles = 0x7FFFFFFF;
                        r.Enabled = true;
                        pol.Rules.Add(r);
                    }
        }

        public static long? Pingar(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return null;
            var l = new List<long>();
            using (var p = new Ping())
                for (int i = 0; i < 3; i++)
                    try { var r = p.Send(ip, 1200); if (r.Status == IPStatus.Success) l.Add(r.RoundtripTime); } catch { }
            return l.Count == 0 ? (long?)null : l.Min();
        }

        /// <summary>--servidores [--listar]</summary>
        public static int Rodar(string[] args)
        {
            if (args.Contains("--listar"))
            {
                var l = Carregar(out string o);
                var b = Bloqueadas();
                Console.WriteLine($"{l.Count} regiões ({o}); Overwatch.exe: {string.Join(" | ", AcharExes())}");
                foreach (var r in l) Console.WriteLine($"  {(b.Contains(r.Token) ? "BLOQUEADA" : "liberada "),-9} {r.Token,-6} {r.Nome,-32} ping {Pingar(r.Ping)?.ToString() ?? "—"} ms");
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new JanelaServidores());
            return 0;
        }
    }

    class JanelaServidores : Form
    {
        readonly ListView lista = new ListView();
        readonly Label aviso = new Label();
        readonly Button bAplicar = new Button(), bLiberar = new Button(), bFechar = new Button(), bExe = new Button();
        List<ServidoresOW.Regiao> regioes = new List<ServidoresOW.Regiao>();
        List<string> exes = new List<string>();

        public JanelaServidores()
        {
            Text = $"{Program.Nome} — Servidor do Overwatch";
            Font = new Font("Segoe UI", 10f);
            BackColor = Color.FromArgb(244, 248, 245);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(760, 600);
            MinimumSize = new Size(640, 500);
            try { Icon = Folha.Icone; } catch { }

            var topo = new Label
            {
                Dock = DockStyle.Top, Height = 96, Padding = new Padding(18, 12, 18, 8),
                BackColor = Color.FromArgb(12, 38, 24), ForeColor = Color.FromArgb(225, 242, 229),
                Text = "🌎 Servidor do Overwatch\nMarque SÓ as regiões onde você quer jogar e clique em Aplicar. As outras ficam bloqueadas no Firewall do Windows " +
                       "apenas para o Overwatch (o resto do PC não muda). Feche o Overwatch antes; se a fila demorar muito, libere mais uma região.",
            };
            lista.Dock = DockStyle.Fill;
            lista.View = View.Details;
            lista.CheckBoxes = true;
            lista.FullRowSelect = true;
            lista.BorderStyle = BorderStyle.None;
            lista.Columns.Add("Jogar nesta região", 330);
            lista.Columns.Add("Ping", 90);
            lista.Columns.Add("Agora", 160);
            lista.SmallImageList = new ImageList { ImageSize = new Size(1, 30) };

            aviso.Dock = DockStyle.Bottom;
            aviso.Height = 54;
            aviso.Padding = new Padding(14, 4, 14, 0);
            aviso.ForeColor = Color.FromArgb(70, 100, 80);
            aviso.Text = "Carregando a lista de servidores...";

            var baixo = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 8) };
            void Estilo(Button b, string t, Color fundo, Color texto)
            {
                b.Text = t; b.AutoSize = true; b.Height = 36; b.FlatStyle = FlatStyle.Flat; b.BackColor = fundo; b.ForeColor = texto;
                b.Padding = new Padding(10, 0, 10, 0); b.Margin = new Padding(6, 0, 0, 0); b.Cursor = Cursors.Hand;
                b.FlatAppearance.BorderColor = Color.FromArgb(196, 218, 202);
            }
            Estilo(bFechar, "← Menu principal", Color.White, Color.Black);
            Estilo(bAplicar, "Aplicar", Color.FromArgb(22, 163, 74), Color.White);
            bAplicar.Font = new Font("Segoe UI Semibold", 10f);
            Estilo(bLiberar, "Liberar todos", Color.White, Color.Black);
            Estilo(bExe, "Achar Overwatch.exe...", Color.White, Color.Black);
            baixo.Controls.AddRange(new Control[] { bFechar, bAplicar, bLiberar, bExe });
            bFechar.Click += (s, e) => Close();
            bAplicar.Click += (s, e) => Aplicar(false);
            bLiberar.Click += (s, e) => Aplicar(true);
            bExe.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Overwatch.exe|Overwatch.exe|Programas (*.exe)|*.exe", Title = "Onde está o Overwatch.exe? (pasta do jogo, _retail_)" })
                    if (d.ShowDialog(this) == DialogResult.OK) { ServidoresOW.LembrarExe(d.FileName); exes = ServidoresOW.AcharExes(); Atualizar(); }
            };

            Controls.Add(lista);
            Controls.Add(aviso);
            Controls.Add(baixo);
            Controls.Add(topo);
            bAplicar.Enabled = bLiberar.Enabled = false;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            string origem = null;
            await Task.Run(() => { regioes = ServidoresOW.Carregar(out origem); exes = ServidoresOW.AcharExes(); });
            if (regioes.Count == 0)
            {
                aviso.Text = "Não consegui baixar a lista de servidores (sem internet?). Tente de novo mais tarde.";
                return;
            }
            var bloq = ServidoresOW.Bloqueadas();
            lista.BeginUpdate();
            foreach (var r in regioes)
            {
                var it = new ListViewItem(r.Nome) { Tag = r, Checked = !bloq.Contains(r.Token) };
                it.SubItems.Add("...");
                it.SubItems.Add(bloq.Contains(r.Token) ? "bloqueada" : "liberada");
                lista.Items.Add(it);
            }
            lista.EndUpdate();
            Atualizar(origem);
            // ping de cada região em paralelo
            foreach (ListViewItem it in lista.Items)
            {
                var item = it;
                var r = (ServidoresOW.Regiao)item.Tag;
                _ = Task.Run(() => ServidoresOW.Pingar(r.Ping)).ContinueWith(t => BeginInvoke(new Action(() =>
                {
                    r.Ms = t.Result;
                    item.SubItems[1].Text = t.Result == null ? "—" : t.Result + " ms";
                    item.SubItems[1].ForeColor = t.Result == null ? Color.Gray : t.Result < 60 ? Color.FromArgb(22, 140, 60) : t.Result < 130 ? Color.FromArgb(200, 120, 0) : Color.FromArgb(200, 40, 40);
                    item.UseItemStyleForSubItems = false;
                })));
            }
        }

        void Atualizar(string origem = null)
        {
            bAplicar.Enabled = bLiberar.Enabled = regioes.Count > 0 && exes.Count > 0;
            string onde = exes.Count == 0 ? "⚠ Não achei o Overwatch.exe: clique em \"Achar Overwatch.exe...\"." : "Overwatch: " + string.Join("  ·  ", exes);
            aviso.Text = onde + $"\nLista de servidores do projeto dropship (stowmyy){(origem == "cópia salva" ? " — sem internet, usando a última cópia" : "")}. Não use o dropship junto, para um não desfazer o outro.";
        }

        void Aplicar(bool liberarTudo)
        {
            if (!Ajustes.EhAdmin()) { MessageBox.Show(this, "Precisa abrir como administrador (pelo botão na tela inicial).", Text); return; }
            var bloquear = liberarTudo ? new List<ServidoresOW.Regiao>()
                : lista.Items.Cast<ListViewItem>().Where(i => !i.Checked).Select(i => (ServidoresOW.Regiao)i.Tag).ToList();
            if (!liberarTudo && bloquear.Count == regioes.Count) { MessageBox.Show(this, "Marque pelo menos uma região para jogar.", Text); return; }
            if (Process.GetProcessesByName("Overwatch").Length > 0)
                MessageBox.Show(this, "O Overwatch está aberto: a escolha vale a partir da próxima partida. Se cair numa região bloqueada, saia da fila e entre de novo.", Text);
            try
            {
                ServidoresOW.Aplicar(bloquear, exes);
                var b = ServidoresOW.Bloqueadas();
                foreach (ListViewItem i in lista.Items)
                {
                    var r = (ServidoresOW.Regiao)i.Tag;
                    i.Checked = !b.Contains(r.Token);
                    i.SubItems[2].Text = b.Contains(r.Token) ? "bloqueada" : "liberada";
                }
                var liberadas = lista.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => i.Text);
                MessageBox.Show(this, liberarTudo ? "Todas as regiões liberadas (regras do FPS De Elite removidas do firewall)." : "Pronto! O Overwatch só vai conectar em:\n• " + string.Join("\n• ", liberadas), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Não consegui mudar o firewall: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
