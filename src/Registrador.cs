using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>
    /// Registrador de quedas: enquanto você joga, mede a cada segundo o roteador, a internet e o servidor do
    /// Overwatch, conta as portas de rede (e quem gasta) e anota quando o Windows avisa que acabaram.
    /// Na hora que cair, Ctrl+Alt+M marca o momento e diz onde provavelmente foi o problema.
    /// </summary>
    class Registrador : Form
    {
        static readonly Color Escuro = Color.FromArgb(12, 38, 24), Verde = Color.FromArgb(22, 163, 74), Fundo = Color.FromArgb(242, 247, 243),
            Amarelo = Color.FromArgb(217, 119, 6), Vermelho = Color.FromArgb(220, 38, 38), Cinza = Color.FromArgb(110, 125, 115);

        public static string PastaLogs => Path.Combine(Ajustes.Pasta, "quedas");

        class Alvo
        {
            public string Nome, Curto, Ip, Explica;
            public readonly Queue<(DateTime t, long ms)> Amostras = new Queue<(DateTime, long)>(); // ms = -1 → sem resposta
            public DateTime? PerdaDesde;
            public int PerdaSeguidas;
            public Label LNome, LMs, LInfo;
        }

        readonly List<Alvo> alvos = new List<Alvo>();
        readonly ListView eventos = new ListView();
        readonly Label lPortas = new Label(), lPortasInfo = new Label(), lStatus = new Label();
        readonly Timer relogio = new Timer { Interval = 1000 };
        readonly List<(DateTime t, string tipo, string texto)> historico = new List<(DateTime, string, string)>();
        EventLogWatcher vigia;
        int tick, ultimoTcp, ultimoUdp;
        string topPortas = "";
        DateTime ultimoAvisoPortas = DateTime.MinValue;
        bool owAberto, pingando;
        const int HotkeyId = 0x4D51;
        static readonly (uint mod, Keys tecla, string nome)[] Atalhos =
        {
            (0x1 | 0x2, Keys.M, "Ctrl + Alt + M"), (0x1 | 0x2, Keys.Q, "Ctrl + Alt + Q"), (0x2 | 0x4, Keys.F12, "Ctrl + Shift + F12"), (0x1 | 0x2, Keys.F12, "Ctrl + Alt + F12"),
        };
        string atalho;
        readonly Label lAtalho = new Label();
        readonly Label lVeredito = new Label();
        Panel painelVeredito;

        public Registrador()
        {
            Text = $"Registrador de quedas · {Program.Nome}";
            Font = new Font("Segoe UI", 10f);
            BackColor = Fundo;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(900, 700);
            MinimumSize = new Size(760, 560);
            try { Icon = Folha.Icone; } catch { }

            // ---------- topo
            var topo = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Escuro };
            topo.Controls.Add(new PictureBox { Image = Folha.Imagem(40, false), Size = new Size(40, 40), Location = new Point(20, 14), BackColor = Color.Transparent });
            topo.Controls.Add(new Label { Text = "Registrador de quedas", Font = new Font("Segoe UI Semibold", 17f), ForeColor = Color.White, AutoSize = true, Location = new Point(66, 12), BackColor = Color.Transparent });
            lAtalho.ForeColor = Color.FromArgb(170, 215, 180); lAtalho.AutoSize = true; lAtalho.Location = new Point(70, 56); lAtalho.BackColor = Color.Transparent;
            topo.Controls.Add(lAtalho);

            // ---------- painéis ao vivo
            var grade = new TableLayoutPanel { Dock = DockStyle.Top, Height = 132, ColumnCount = 4, RowCount = 1, Padding = new Padding(12, 12, 12, 4), BackColor = Fundo };
            for (int i = 0; i < 4; i++) grade.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var gw = Gateway();
            alvos.Add(new Alvo { Nome = "🏠 Roteador", Curto = "roteador", Ip = gw?.ToString(), Explica = "Se só ele falha: cabo, placa de rede ou roteador da sua casa." });
            alvos.Add(new Alvo { Nome = "🌐 Internet", Curto = "internet", Ip = "1.1.1.1", Explica = "Se o roteador está ok e a internet falha: a operadora." });
            alvos.Add(new Alvo { Nome = "🎯 Servidor OW", Curto = "servidor", Ip = null, Explica = "Se só o servidor falha: o caminho até a Blizzard." });
            int col = 0;
            foreach (var a in alvos) grade.Controls.Add(Painel(a), col++, 0);
            var pPortas = Caixa();
            lPortas.Text = "Portas"; lPortas.Font = new Font("Segoe UI Semibold", 10f); lPortas.Dock = DockStyle.Top; lPortas.Height = 22; lPortas.ForeColor = Color.FromArgb(30, 40, 34);
            lPortasInfo.Dock = DockStyle.Fill; lPortasInfo.ForeColor = Cinza; lPortasInfo.Font = new Font("Segoe UI", 9f); lPortasInfo.Text = "contando...";
            pPortas.Controls.Add(lPortasInfo); pPortas.Controls.Add(lPortas);
            grade.Controls.Add(pPortas, 3, 0);

            // ---------- lista de acontecimentos
            eventos.Dock = DockStyle.Fill;
            eventos.View = View.Details;
            eventos.FullRowSelect = true;
            eventos.ShowItemToolTips = true;
            eventos.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            eventos.BorderStyle = BorderStyle.None;
            eventos.Font = new Font("Segoe UI", 9.5f);
            eventos.Columns.Add("Hora", 80);
            eventos.Columns.Add("O que aconteceu", 760);
            var moldura = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 8, 20, 8), BackColor = Fundo };
            var tituloLista = new Label { Text = "O que aconteceu (fica salvo num arquivo por dia)", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Color.FromArgb(30, 40, 34) };
            moldura.Controls.Add(eventos);
            moldura.Controls.Add(tituloLista);

            // ---------- rodapé
            var baixo = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.White, Padding = new Padding(16, 11, 16, 11) };
            baixo.Paint += (s, e) => { using (var p = new Pen(Color.FromArgb(214, 230, 218))) e.Graphics.DrawLine(p, 0, 0, baixo.Width, 0); };
            var bMarcar = Botao("📍 Marcar queda agora", Vermelho, Color.White);
            bMarcar.Width = 210;
            bMarcar.Click += (s, e) => MarcarQueda();
            var bPasta = Botao("Abrir pasta dos registros", Color.White, Color.FromArgb(30, 40, 34));
            bPasta.Width = 210;
            bPasta.FlatAppearance.BorderSize = 1;
            bPasta.FlatAppearance.BorderColor = Color.FromArgb(200, 215, 205);
            bPasta.Click += (s, e) => { Directory.CreateDirectory(PastaLogs); try { Process.Start("explorer.exe", PastaLogs); } catch { } };
            var bFechar = Botao("Fechar", Color.White, Color.FromArgb(30, 40, 34));
            bFechar.FlatAppearance.BorderSize = 1;
            bFechar.FlatAppearance.BorderColor = Color.FromArgb(200, 215, 205);
            bFechar.Click += (s, e) => Close();
            lStatus.Dock = DockStyle.Fill; lStatus.TextAlign = ContentAlignment.MiddleLeft; lStatus.ForeColor = Cinza; lStatus.Font = new Font("Segoe UI", 9f);
            var bMenu = Botao("← Menu principal", Color.White, Color.FromArgb(30, 40, 34));
            bMenu.Width = 160;
            bMenu.FlatAppearance.BorderSize = 1;
            bMenu.FlatAppearance.BorderColor = Color.FromArgb(200, 215, 205);
            bMenu.Click += (s, e) => AbrirMenu();
            new ToolTip().SetToolTip(bMenu, "Abre o menu principal. O registrador continua medindo.");
            bMarcar.Dock = DockStyle.Left; bPasta.Dock = DockStyle.Left; bFechar.Dock = DockStyle.Right; bMenu.Dock = DockStyle.Right;
            baixo.Controls.Add(lStatus);
            baixo.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 10, BackColor = Color.White });
            baixo.Controls.Add(bPasta);
            baixo.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 10, BackColor = Color.White });
            baixo.Controls.Add(bMarcar);
            baixo.Controls.Add(bMenu);
            baixo.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 10, BackColor = Color.White });
            baixo.Controls.Add(bFechar);

            lVeredito.Dock = DockStyle.Top;
            lVeredito.Visible = false;
            lVeredito.Padding = new Padding(14, 8, 14, 8);
            lVeredito.Margin = new Padding(18, 0, 18, 0);
            lVeredito.BackColor = Color.FromArgb(254, 226, 226);
            lVeredito.ForeColor = Color.FromArgb(127, 29, 29);
            lVeredito.Font = new Font("Segoe UI Semibold", 10f);
            var mVer = new Panel { Dock = DockStyle.Top, Padding = new Padding(18, 4, 18, 0), BackColor = Fundo, Height = 0, Visible = false };
            mVer.Controls.Add(lVeredito);
            painelVeredito = mVer;

            Controls.Add(moldura);
            Controls.Add(mVer);
            Controls.Add(grade);
            Controls.Add(baixo);
            Controls.Add(topo);

            relogio.Tick += (s, e) => Tique();
        }

        // =====================================================================================
        // Montagem da tela
        // =====================================================================================
        Panel Caixa()
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(6), BackColor = Color.White, Padding = new Padding(12, 8, 10, 8) };
            p.Paint += (s, e) => { using (var pen = new Pen(Color.FromArgb(214, 230, 218))) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            return p;
        }

        Control Painel(Alvo a)
        {
            var p = Caixa();
            a.LNome = new Label { Text = a.Nome, Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Color.FromArgb(30, 40, 34) };
            a.LMs = new Label { Text = "—", Dock = DockStyle.Top, Height = 38, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Cinza };
            a.LInfo = new Label { Text = a.Ip ?? "procurando...", Dock = DockStyle.Fill, ForeColor = Cinza, Font = new Font("Segoe UI", 9f) };
            p.Controls.Add(a.LInfo); p.Controls.Add(a.LMs); p.Controls.Add(a.LNome);
            new ToolTip().SetToolTip(a.LMs, a.Explica);
            return p;
        }

        static Button Botao(string t, Color fundo, Color letra)
        {
            var b = new Button { Text = t, FlatStyle = FlatStyle.Flat, BackColor = fundo, ForeColor = letra, Font = new Font("Segoe UI Semibold", 10f), Width = 110, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        // =====================================================================================
        // Início / fim
        // =====================================================================================
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Tenta alguns atalhos (algum outro programa pode já usar o primeiro).
            atalho = null;
            foreach (var (mod, tecla, nome) in Atalhos)
                if (RegisterHotKey(Handle, HotkeyId, mod | 0x4000 /* NOREPEAT */, (uint)tecla)) { atalho = nome; break; }
            lAtalho.Text = atalho != null
                ? $"Deixe aberto enquanto joga. Caiu a partida? Aperte {atalho} (funciona dentro do jogo) e eu digo onde foi o problema."
                : "Deixe aberto enquanto joga. Caiu a partida? Clique em \"Marcar queda agora\" e eu digo onde foi o problema.";
            Anotar("info", $"Registrador ligado. {(atalho != null ? $"Atalho {atalho} pronto." : "Nenhum atalho livre: use o botão vermelho.")}");
            if (alvos[0].Ip == null) Anotar("alerta", "Não achei o roteador (sem rota padrão?). Sigo medindo internet e servidor.");
            int esg = Ajustes.PortasEsgotadas(30);
            if (esg > 0) Anotar("alerta", $"Nos últimos 30 dias o Windows avisou {esg} vez(es) que as portas de rede acabaram. Se acontecer agora, eu anoto quem estava gastando.");

            Task.Run(() =>
            {
                try
                {
                    var regs = ServidoresOW.Carregar(out _);
                    var br = regs.FirstOrDefault(r => r.Titulo.StartsWith("brazil", StringComparison.OrdinalIgnoreCase))
                          ?? regs.Where(r => !string.IsNullOrEmpty(r.Ping)).OrderBy(r => ServidoresOW.Pingar(r.Ping) ?? long.MaxValue).FirstOrDefault();
                    var bloq = ServidoresOW.Bloqueadas();
                    BeginInvoke(new Action(() =>
                    {
                        if (br != null) { alvos[2].Ip = br.Ping; alvos[2].LNome.Text = "🎯 " + br.Nome; alvos[2].LInfo.Text = br.Ping; }
                        else Anotar("alerta", "Não consegui a lista de servidores do Overwatch; sigo medindo roteador e internet.");
                        if (bloq.Count > 0)
                            Anotar("alerta", $"Bloqueio de regiões ATIVO ({bloq.Count} região(ões) bloqueadas). Se cair muito, teste uma noite com \"Liberar todos\" para comparar.");
                    }));
                }
                catch { }
            });

            try
            {
                var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Tcpip'] and (EventID=4231 or EventID=4266)]]");
                vigia = new EventLogWatcher(q);
                vigia.EventRecordWritten += (s, ev) =>
                {
                    int id = ev.EventRecord?.Id ?? 0;
                    var top = ContarPortas();
                    BeginInvoke(new Action(() => Anotar("grave",
                        $"🚨 O Windows avisou: ACABARAM as portas {(id == 4266 ? "UDP (o tipo que o Overwatch usa)" : "TCP")}. Quem mais gastava: {top.top}")));
                };
                vigia.Enabled = true;
            }
            catch { Anotar("info", "Não consegui vigiar o log do Windows (portas); sigo contando a cada 5 s."); }

            NetworkChange.NetworkAvailabilityChanged += (s, ev) => BeginInvoke(new Action(() =>
                Anotar(ev.IsAvailable ? "info" : "grave", ev.IsAvailable ? "Rede voltou." : "🚨 O Windows ficou SEM rede (cabo/placa/Wi-Fi caiu).")));
            NetworkChange.NetworkAddressChanged += (s, ev) => BeginInvoke(new Action(() => Anotar("alerta", "A rede mudou de endereço (placa reiniciou, VPN ligou/desligou ou o roteador renovou o IP).")));

            relogio.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            relogio.Stop();
            try { UnregisterHotKey(Handle, HotkeyId); } catch { }
            try { if (vigia != null) { vigia.Enabled = false; vigia.Dispose(); } } catch { }
            Anotar("info", $"Registrador desligado ({e.CloseReason}).");
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 /* WM_HOTKEY */ && m.WParam.ToInt32() == HotkeyId) MarcarQueda();
            base.WndProc(ref m);
        }

        // =====================================================================================
        // Medições
        // =====================================================================================
        async void Tique()
        {
            tick++;
            if (!pingando)
            {
                pingando = true;
                try
                {
                    var agora = DateTime.Now;
                    var tarefas = alvos.Select(a => Medir(a.Ip)).ToArray();
                    var res = await Task.WhenAll(tarefas);
                    for (int i = 0; i < alvos.Count; i++) Registrar(alvos[i], agora, res[i]);
                }
                finally { pingando = false; }
            }

            if (tick % 5 == 0)
            {
                var r = await Task.Run(() => ContarPortas());
                ultimoTcp = r.tcp; ultimoUdp = r.udp; topPortas = r.top;
                lPortasInfo.Text = $"TCP {r.tcp:N0} · UDP {r.udp:N0}\nde ~16 mil cada\nmais: {r.top}";
                lPortasInfo.ForeColor = Math.Max(r.tcp, r.udp) > 12000 ? Vermelho : Math.Max(r.tcp, r.udp) > 6000 ? Amarelo : Cinza;
                if (Math.Max(r.tcp, r.udp) > 8000 && DateTime.Now - ultimoAvisoPortas > TimeSpan.FromMinutes(1))
                {
                    ultimoAvisoPortas = DateTime.Now;
                    Anotar("alerta", $"Portas subindo: TCP {r.tcp:N0}, UDP {r.udp:N0}. Quem mais gasta: {r.top}");
                }

                bool ow = Process.GetProcessesByName("Overwatch").Length > 0;
                if (ow != owAberto) { owAberto = ow; Anotar("info", ow ? "🎮 Overwatch aberto." : "Overwatch fechado."); }
            }

            if (tick % 60 == 0) Resumo();
            lStatus.Text = $"Medindo há {TimeSpan.FromSeconds(tick):hh\\:mm\\:ss} · registro de hoje: {Path.GetFileName(ArqHoje)}";
        }

        static async Task<long> Medir(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return -2;
            try
            {
                using (var p = new Ping())
                {
                    var r = await p.SendPingAsync(ip, 1000);
                    return r.Status == IPStatus.Success ? r.RoundtripTime : -1;
                }
            }
            catch { return -1; }
        }

        void Registrar(Alvo a, DateTime t, long ms)
        {
            if (ms == -2) return;
            a.Amostras.Enqueue((t, ms));
            while (a.Amostras.Count > 600) a.Amostras.Dequeue();
            var ultMin = a.Amostras.Where(x => x.t > t.AddSeconds(-60)).ToList();
            int perdas = ultMin.Count(x => x.ms < 0);
            var oks = ultMin.Where(x => x.ms >= 0).Select(x => x.ms).OrderBy(x => x).ToList();
            long mediana = oks.Count > 0 ? oks[oks.Count / 2] : 0;

            a.LMs.Text = ms < 0 ? "sem resposta" : $"{ms} ms";
            a.LMs.Font = new Font("Segoe UI Semibold", ms < 0 ? 13f : 20f);
            a.LMs.ForeColor = ms < 0 ? Vermelho : perdas > 0 ? Amarelo : Verde;
            a.LInfo.Text = $"{a.Ip}\nperdas no último minuto: {perdas}";

            if (ms < 0)
            {
                if (a.PerdaDesde == null) a.PerdaDesde = t;
                a.PerdaSeguidas++;
                if (a.PerdaSeguidas == 3) Anotar("grave", $"{a.Nome}: parou de responder ({Desde(a.PerdaDesde.Value)}).");
            }
            else
            {
                if (a.PerdaDesde != null)
                {
                    int s = a.PerdaSeguidas;
                    Anotar(s >= 3 ? "grave" : "alerta", $"{a.Nome}: {s} s sem resposta ({a.PerdaDesde:HH:mm:ss} → {t:HH:mm:ss}).");
                    a.PerdaDesde = null;
                    a.PerdaSeguidas = 0;
                }
                if (oks.Count >= 20 && ms > Math.Max(80, mediana * 4))
                    Anotar("alerta", $"{a.Nome}: pico de {ms} ms (normal ~{mediana} ms).");
            }
        }

        static string Desde(DateTime t) => $"desde {t:HH:mm:ss}";

        void Resumo()
        {
            var partes = alvos.Where(a => a.Ip != null).Select(a =>
            {
                var m = a.Amostras.Where(x => x.t > DateTime.Now.AddSeconds(-60)).ToList();
                var oks = m.Where(x => x.ms >= 0).ToList();
                return $"{a.Curto} {m.Count(x => x.ms < 0)}/{m.Count} perdas, média {(oks.Count > 0 ? oks.Average(x => x.ms) : 0):0} ms";
            });
            Gravar("resumo", $"{string.Join(" | ", partes)} | portas TCP {ultimoTcp} UDP {ultimoUdp}{(owAberto ? " | OW aberto" : "")}");
        }


        // =====================================================================================
        // Marcar queda
        // =====================================================================================
        void MarcarQueda()
        {
            var agora = DateTime.Now;
            var janela = agora.AddSeconds(-90);
            int Perdas(Alvo a) => a.Amostras.Count(x => x.t >= janela && x.ms < 0);
            int pr = Perdas(alvos[0]), pi = Perdas(alvos[1]), ps = Perdas(alvos[2]);
            bool portas = historico.Any(h => h.t >= agora.AddMinutes(-3) && h.texto.Contains("ACABARAM as portas"));
            bool semRede = historico.Any(h => h.t >= janela && (h.texto.Contains("SEM rede") || h.texto.Contains("mudou de endereço")));
            bool temSrv = alvos[2].Ip != null;

            string veredito;
            if (portas) veredito = "as PORTAS de rede do Windows acabaram — um programa no seu PC esgotou tudo (veja quem acima). Use o ajuste \"Dobrar a faixa de portas\" e feche/atualize esse programa.";
            else if (semRede) veredito = "a PLACA DE REDE / conexão do PC caiu ou reiniciou. Confira o cabo e use o ajuste \"desligar a economia de energia da placa\".";
            else if (pr > 0) veredito = "falhou até o ROTEADOR da sua casa: cabo, placa de rede, roteador ou os APs. Não é a Blizzard.";
            else if (pi > 0) veredito = "a casa estava ok mas a INTERNET falhou: problema na operadora (Vivo).";
            else if (temSrv && ps > 0) veredito = "casa e internet ok, mas o caminho até o SERVIDOR do Overwatch falhou: rota da operadora até a Blizzard ou o servidor.";
            else veredito = "do seu lado estava TUDO ok (roteador, internet e servidor responderam). O mais provável é o servidor/jogo da Blizzard — há muitos relatos de quedas no servidor da América do Sul.";

            if (ultimoTcp == 0 && ultimoUdp == 0) { var c = ContarPortas(); ultimoTcp = c.tcp; ultimoUdp = c.udp; }
            int amostras = alvos[1].Amostras.Count(x => x.t >= janela);
            if (amostras < 20) veredito += $" (atenção: só {amostras} s de medição antes da marca — deixe o registrador aberto desde o começo da partida)";
            lVeredito.Text = $"📍 Queda marcada às {agora:HH:mm:ss}. Provável: {veredito}";
            lVeredito.Visible = painelVeredito.Visible = true;
            using (var gr = CreateGraphics())
                painelVeredito.Height = (int)gr.MeasureString(lVeredito.Text, lVeredito.Font, painelVeredito.ClientSize.Width - 36 - 28).Height + 30;
            lVeredito.Height = painelVeredito.Height - 4;
            Anotar("queda", $"📍 QUEDA MARCADA. Últimos 90 s: roteador {pr} perdas · internet {pi} · servidor {(temSrv ? ps.ToString() : "—")} · portas TCP {ultimoTcp} UDP {ultimoUdp}. Provável: {veredito}");
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            if (WindowState == FormWindowState.Minimized) FlashWindow(Handle, true);
        }

        // =====================================================================================
        // Anotações (tela + arquivo)
        // =====================================================================================
        string ArqHoje => Path.Combine(PastaLogs, $"quedas_{DateTime.Now:yyyy-MM-dd}.txt");

        void Anotar(string tipo, string texto)
        {
            var t = DateTime.Now;
            historico.Add((t, tipo, texto));
            if (historico.Count > 2000) historico.RemoveRange(0, 500);
            var it = new ListViewItem(t.ToString("HH:mm:ss"));
            it.SubItems.Add(texto);
            it.ToolTipText = texto;
            it.ForeColor = tipo == "grave" ? Vermelho : tipo == "alerta" ? Amarelo : tipo == "queda" ? Color.White : Color.FromArgb(40, 60, 48);
            if (tipo == "queda") { it.BackColor = Vermelho; it.Font = new Font(eventos.Font, FontStyle.Bold); }
            if (!IsDisposed)
            {
                eventos.Items.Insert(0, it);
                if (eventos.Items.Count > 500) eventos.Items.RemoveAt(eventos.Items.Count - 1);
                eventos.Columns[1].Width = Math.Max(400, eventos.ClientSize.Width - eventos.Columns[0].Width - 4);
            }
            Gravar(tipo, texto);
        }

        void Gravar(string tipo, string texto)
        {
            try
            {
                Directory.CreateDirectory(PastaLogs);
                File.AppendAllText(ArqHoje, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{tipo}\t{texto}\r\n", Encoding.UTF8);
            }
            catch { }
        }

        // =====================================================================================
        // Portas por programa (TCP + UDP, IPv4 + IPv6)
        // =====================================================================================
        static (int tcp, int udp, string top) ContarPortas()
        {
            var porPid = new Dictionary<int, int>();
            int tcp = Tabela(true, 2, 24, 20, porPid) + Tabela(true, 23, 56, 52, porPid);
            int udp = Tabela(false, 2, 12, 8, porPid) + Tabela(false, 23, 28, 24, porPid);
            var top = porPid.OrderByDescending(x => x.Value).Take(3).Select(x => $"{NomeProc(x.Key)} ({x.Value})");
            return (tcp, udp, string.Join(", ", top));
        }

        static string NomeProc(int pid)
        {
            if (pid == 0) return "sistema";
            if (pid == 4) return "Windows";
            try { using (var p = Process.GetProcessById(pid)) return p.ProcessName; } catch { return "pid " + pid; }
        }

        /// <summary>Lê a tabela de conexões do Windows e soma as conexões de cada programa.</summary>
        static int Tabela(bool tcp, int af, int tamLinha, int offPid, Dictionary<int, int> porPid)
        {
            int tam = 0;
            const int TCP_TABLE_OWNER_PID_ALL = 5, UDP_TABLE_OWNER_PID = 1;
            for (int tent = 0; tent < 4; tent++)
            {
                IntPtr buf = IntPtr.Zero;
                try
                {
                    if (tam > 0) buf = Marshal.AllocHGlobal(tam);
                    uint r = tcp ? GetExtendedTcpTable(buf, ref tam, false, af, TCP_TABLE_OWNER_PID_ALL, 0)
                                 : GetExtendedUdpTable(buf, ref tam, false, af, UDP_TABLE_OWNER_PID, 0);
                    if (r == 122 /* buffer pequeno */) { tam += 4096; continue; }
                    if (r != 0) return 0;
                    int n = Marshal.ReadInt32(buf);
                    for (int i = 0; i < n; i++)
                    {
                        int pid = Marshal.ReadInt32(buf, 4 + i * tamLinha + offPid);
                        porPid[pid] = porPid.TryGetValue(pid, out int c) ? c + 1 : 1;
                    }
                    return n;
                }
                finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
            }
            return 0;
        }

        static IPAddress Gateway()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            }
            catch { return null; }
        }

        /// <summary>Traz o menu principal para a frente (ou abre um, se foi fechado). O registrador continua rodando.</summary>
        void AbrirMenu()
        {
            try
            {
                int eu = Process.GetCurrentProcess().Id;
                string tituloMenu = $"{Program.Nome} {Program.Versao}";
                var menu = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)
                    .FirstOrDefault(p => p.Id != eu && p.MainWindowHandle != IntPtr.Zero && (p.MainWindowTitle == tituloMenu || p.MainWindowTitle.StartsWith(tituloMenu + " ·")));
                if (menu != null) { ShowWindow(menu.MainWindowHandle, 9 /* SW_RESTORE */); SetForegroundWindow(menu.MainWindowHandle); }
                else Process.Start(Application.ExecutablePath);
            }
            catch { }
        }

        public static int Rodar()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Registrador());
            return 0;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint GetExtendedTcpTable(IntPtr p, ref int tam, bool ordenar, int af, int classe, uint res);
        [DllImport("iphlpapi.dll", SetLastError = true)] static extern uint GetExtendedUdpTable(IntPtr p, ref int tam, bool ordenar, int af, int classe, uint res);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool FlashWindow(IntPtr h, bool invert);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    }
}
