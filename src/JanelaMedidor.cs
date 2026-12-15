using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>
    /// Medidor de engasgos: acha o jogo que está na tela, grava cada quadro entre "começar" e "parar" e explica
    /// o que segura o FPS e com o que as travadas coincidem. Só lê: não muda nada no PC nem toca no jogo.
    /// </summary>
    class JanelaMedidor : Form
    {
        static readonly Color Escuro = Color.FromArgb(12, 38, 24), Verde = Color.FromArgb(22, 163, 74), Fundo = Color.FromArgb(242, 247, 243), Texto = Color.FromArgb(30, 40, 34),
            Vermelho = Color.FromArgb(220, 38, 38), Cinza = Color.FromArgb(110, 125, 115), Borda = Color.FromArgb(200, 215, 205);
        const int HotkeyId = 0x4D52, MaxSegundos = 3600;
        // Nada de Alt + F1..F12: são da sobreposição da NVIDIA (Alt + F10 salva o replay) e tiram o jogo da frente.
        static readonly (uint mod, Keys tecla, string nome)[] Atalhos =
        {
            (0x1 | 0x2, Keys.G, "Ctrl + Alt + G"), (0x1 | 0x2, Keys.J, "Ctrl + Alt + J"), (0x1 | 0x2, Keys.K, "Ctrl + Alt + K"), (0x2 | 0x4, Keys.F9, "Ctrl + Shift + F9"),
        };

        readonly Quadros quadros = new Quadros();
        readonly object trava = new object();
        Thread laco;
        volatile bool fim;
        // protegidos por "trava"
        int alvo; string alvoNome; bool medindo; List<Segundo> segundos = new List<Segundo>(); long inicio;

        readonly Label lAtalho = new Label(), lStatus = new Label();
        readonly Label[] lValor = new Label[4], lInfo = new Label[4];
        readonly TextBox tNota = new TextBox(), tResultado = new TextBox();
        readonly NumericUpDown nAntes = new NumericUpDown();
        readonly ListView lista = new ListView();
        readonly Grafico grafico = new Grafico();
        Button bMedir, bCopiar, bComparar;
        List<Medicao> medicoes = new List<Medicao>();
        string atalho;
        bool calculando;

        public JanelaMedidor()
        {
            Text = $"Medidor de engasgos · {Program.Nome}";
            Font = new Font("Segoe UI", 10f);
            BackColor = Fundo;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(980, 800);
            MinimumSize = new Size(860, 700);
            try { Icon = Folha.Icone; } catch { }

            // ---------- topo
            var topo = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Escuro };
            topo.Controls.Add(new PictureBox { Image = Folha.Imagem(40, false), Size = new Size(40, 40), Location = new Point(20, 14), BackColor = Color.Transparent });
            topo.Controls.Add(new Label { Text = "Medidor de engasgos", Font = new Font("Segoe UI Semibold", 17f), ForeColor = Color.White, AutoSize = true, Location = new Point(66, 12), BackColor = Color.Transparent });
            lAtalho.ForeColor = Color.FromArgb(170, 215, 180); lAtalho.AutoSize = true; lAtalho.Location = new Point(70, 54); lAtalho.BackColor = Color.Transparent;
            topo.Controls.Add(lAtalho);

            // ---------- ao vivo
            var grade = new TableLayoutPanel { Dock = DockStyle.Top, Height = 116, ColumnCount = 4, RowCount = 1, Padding = new Padding(12, 10, 12, 0), BackColor = Fundo };
            string[] nomes = { "🎮 FPS agora", "🖥 Placa de vídeo", "🧠 Processador", "💾 Memória" };
            for (int i = 0; i < 4; i++)
            {
                grade.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                var p = Caixa();
                lValor[i] = new Label { Text = "—", Dock = DockStyle.Top, Height = 36, Font = new Font("Segoe UI Semibold", 18f), ForeColor = Cinza };
                lInfo[i] = new Label { Dock = DockStyle.Fill, ForeColor = Cinza, Font = new Font("Segoe UI", 9f), AutoEllipsis = true };
                p.Controls.Add(lInfo[i]); p.Controls.Add(lValor[i]);
                p.Controls.Add(new Label { Text = nomes[i], Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Texto });
                grade.Controls.Add(p, i, 0);
            }

            // ---------- dados da medição
            var dados = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 4, RowCount = 1, Padding = new Padding(18, 8, 18, 4), BackColor = Fundo };
            dados.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dados.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dados.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dados.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            Label Rot(string t) => new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Texto, Margin = new Padding(0, 6, 8, 0) };
            tNota.Dock = DockStyle.Fill; tNota.MaxLength = 80; tNota.Margin = new Padding(0, 2, 20, 0);
            nAntes.Maximum = 1000; nAntes.Dock = DockStyle.Fill; nAntes.Margin = new Padding(0, 2, 0, 0);
            dados.Controls.Add(Rot("Anotação (mapa, o que mudou):"), 0, 0); dados.Controls.Add(tNota, 1, 0);
            dados.Controls.Add(Rot("FPS que eu tinha antes (0 = não sei):"), 2, 0); dados.Controls.Add(nAntes, 3, 0);

            // ---------- gráfico + resultado + lista
            var mGraf = new Panel { Dock = DockStyle.Top, Height = 140, Padding = new Padding(18, 4, 18, 8), BackColor = Fundo };
            grafico.Dock = DockStyle.Fill; mGraf.Controls.Add(grafico);

            tResultado.Multiline = true; tResultado.ReadOnly = true; tResultado.Dock = DockStyle.Fill; tResultado.ScrollBars = ScrollBars.Vertical;
            tResultado.BackColor = Color.White; tResultado.ForeColor = Texto; tResultado.BorderStyle = BorderStyle.None; tResultado.Font = new Font("Segoe UI", 10f);
            tResultado.TabStop = false;
            var mRes = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 0, 18, 6), BackColor = Fundo };
            var branco = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 10, 4, 8) };
            branco.Controls.Add(tResultado); mRes.Controls.Add(branco);

            lista.Dock = DockStyle.Fill; lista.View = View.Details; lista.FullRowSelect = true; lista.HideSelection = false; lista.BorderStyle = BorderStyle.None;
            lista.HeaderStyle = ColumnHeaderStyle.Nonclickable; lista.Font = new Font("Segoe UI", 9.5f); lista.ShowItemToolTips = true;
            foreach (var (t, w) in new[] { ("Quando", 110), ("Jogo", 110), ("Anotação", 230), ("FPS", 60), ("1% piores", 80), ("Travadas/min", 100), ("Quem segura o FPS", 170) }) lista.Columns.Add(t, w);
            lista.SelectedIndexChanged += (s, e) => MostrarSelecao();
            var mLista = new Panel { Dock = DockStyle.Bottom, Height = 158, Padding = new Padding(18, 0, 18, 8), BackColor = Fundo };
            mLista.Controls.Add(lista);
            mLista.Controls.Add(new Label { Text = "Medições salvas (clique para ver; segure Ctrl e marque duas para comparar)", Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI Semibold", 10f), ForeColor = Texto });

            // ---------- rodapé
            var baixo = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.White, Padding = new Padding(16, 11, 16, 11) };
            baixo.Paint += (s, e) => { using (var p = new Pen(Color.FromArgb(214, 230, 218))) e.Graphics.DrawLine(p, 0, 0, baixo.Width, 0); };
            bMedir = Botao("▶ Começar a medir", Verde, Color.White, 190, (s, e) => Alternar());
            bCopiar = Botao("Copiar resumo", Color.White, Texto, 140, (s, e) => { try { Clipboard.SetText(tResultado.Text); lStatus.Text = "Copiado. É só colar no grupo."; } catch { lStatus.Text = "Não consegui copiar; tente de novo."; } });
            bComparar = Botao("Comparar as duas", Color.White, Texto, 150, (s, e) => Comparar());
            var bPasta = Botao("Abrir pasta", Color.White, Texto, 110, (s, e) => { Directory.CreateDirectory(Medicao.Pasta); try { Process.Start("explorer.exe", Medicao.Pasta); } catch { } });
            var bMenu = Botao("← Menu principal", Color.White, Texto, 160, (s, e) => Close());
            lStatus.Dock = DockStyle.Fill; lStatus.TextAlign = ContentAlignment.MiddleLeft; lStatus.ForeColor = Cinza; lStatus.Font = new Font("Segoe UI", 9f);
            baixo.Controls.Add(lStatus);
            foreach (var b in new[] { bPasta, bComparar, bCopiar, bMedir })
            {
                baixo.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 8, BackColor = Color.White });
                b.Dock = DockStyle.Left; baixo.Controls.Add(b);
            }
            bMenu.Dock = DockStyle.Right; baixo.Controls.Add(bMenu);

            Controls.Add(mRes);
            Controls.Add(mLista);
            Controls.Add(mGraf);
            Controls.Add(dados);
            Controls.Add(grade);
            Controls.Add(baixo);
            Controls.Add(topo);
            bCopiar.Enabled = bComparar.Enabled = false;
        }

        static Panel Caixa()
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(6), BackColor = Color.White, Padding = new Padding(12, 8, 8, 6) };
            p.Paint += (s, e) => { using (var pen = new Pen(Color.FromArgb(214, 230, 218))) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            return p;
        }

        static Button Botao(string t, Color fundo, Color letra, int largura, EventHandler clique)
        {
            var b = new Button { Text = t, FlatStyle = FlatStyle.Flat, BackColor = fundo, ForeColor = letra, Font = new Font("Segoe UI Semibold", 10f), Width = largura, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = fundo == Color.White ? 1 : 0;
            b.FlatAppearance.BorderColor = Borda;
            b.Click += clique;
            return b;
        }

        // =====================================================================================
        // Início / fim
        // =====================================================================================
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            foreach (var (mod, tecla, nome) in Atalhos)
                if (RegisterHotKey(Handle, HotkeyId, mod | 0x4000, (uint)tecla)) { atalho = nome; break; }
            lAtalho.Text = atalho != null
                ? $"Dentro do jogo, aperte {atalho} para começar (1 bipe) e de novo para parar (2 bipes). Meça uma partida inteira se puder."
                : "Clique em \"Começar a medir\", volte para o jogo e depois clique em parar. Meça uma partida inteira se puder.";
            Recarregar();
            if (medicoes.Count > 0) nAntes.Value = (decimal)Math.Max(0, Math.Min(1000, medicoes[0].Antes));
            tResultado.Text = "Como usar\r\n\r\n1. Abra o jogo e entre na partida.\r\n2. Comece a medir pelo atalho, jogue normalmente e pare no fim.\r\n3. Volte aqui: o resultado diz o que segura o FPS e com o que as travadas coincidem.\r\n\r\n" +
                "Se o FPS caiu depois de uma atualização, escreva acima quanto você tinha antes. Para mandar no grupo, use \"Copiar resumo\".\r\n\r\nO medidor só lê: não muda nada no PC e não toca no processo do jogo.";
            try { quadros.Iniciar(); }
            catch (Exception ex)
            {
                lStatus.Text = "Não consegui ler os quadros: " + ex.Message;
                bMedir.Enabled = false;
                return;
            }
            laco = new Thread(Laco) { IsBackground = true, Name = "medidor" };
            laco.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool m; lock (trava) m = medindo;
            if ((m || calculando) && e.CloseReason == CloseReason.UserClosing &&
                MessageBox.Show(this, "A medição em andamento será perdida. Fechar mesmo assim?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            fim = true;
            try { UnregisterHotKey(Handle, HotkeyId); } catch { }
            laco?.Join(3000);
            quadros.Dispose();
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId) Alternar();
            base.WndProc(ref m);
        }

        void NaTela(Action a) { try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { } }

        // =====================================================================================
        // Laço de 1 segundo (fora da tela)
        // =====================================================================================
        void Laco()
        {
            Sensores sensores = null;
            int pidSensores = 0, candidato = 0, vezes = 0, eu = Process.GetCurrentProcess().Id;
            long contAlvo = 0, contCand = 0, antes = Stopwatch.GetTimestamp();
            try
            {
                while (!fim)
                {
                    Thread.Sleep(1000);
                    if (fim) break;
                    long agora = Stopwatch.GetTimestamp();
                    double dt = (agora - antes) / (double)Stopwatch.Frequency;
                    GetWindowThreadProcessId(GetForegroundWindow(), out int frente);
                    int pid; bool med; lock (trava) { pid = alvo; med = medindo; }

                    // Jogo fechou?
                    if (pid != 0 && !Vivo(pid))
                    {
                        if (med) NaTela(() => Parar("o jogo fechou"));
                        else lock (trava) { if (alvo == pid) { alvo = 0; alvoNome = null; } }
                        pid = med ? pid : 0;
                    }

                    // Procura o jogo: a janela da frente que entrega 20+ quadros por segundo, por 2 segundos seguidos.
                    if (!med && frente != pid && frente != eu && frente != 0)
                    {
                        long c = quadros.Contar(frente);
                        if (frente != candidato) { candidato = frente; vezes = 0; }
                        else if ((c - contCand) / dt >= 20) vezes++;
                        else vezes = 0;
                        contCand = c;
                        if (vezes >= 2)
                        {
                            string nome = Nome(frente);
                            if (nome != null) { lock (trava) { if (!medindo) { alvo = pid = frente; alvoNome = nome; } } contAlvo = c; }
                            vezes = 0;
                        }
                    }

                    if (pid != pidSensores)
                    {
                        sensores?.Dispose(); sensores = null; pidSensores = pid;
                        if (pid != 0) try { sensores = new Sensores(pid); } catch { }
                        contAlvo = quadros.Contar(pid);
                        antes = Stopwatch.GetTimestamp();
                        NaTela(MostrarJogo);
                        continue;
                    }
                    if (pid == 0) { antes = agora; continue; }

                    Amostra a;
                    try { a = sensores?.Ler() ?? new Amostra(); } catch { a = new Amostra(); }
                    long cont = quadros.Contar(pid);
                    double fps = (cont - contAlvo) / dt;
                    contAlvo = cont;
                    int n2 = 0;
                    lock (trava)
                        if (medindo)
                        {
                            segundos.Add(new Segundo { Ini = Math.Max(antes, inicio), Fim = agora, Frente = frente == pid, A = a });
                            n2 = segundos.Count;
                        }
                    antes = agora;
                    bool naFrente = frente == pid;
                    NaTela(() => MostrarVivo(fps, a, naFrente, n2));
                    if (n2 >= MaxSegundos) NaTela(() => Parar("chegou a 1 hora"));
                }
            }
            finally { sensores?.Dispose(); }
        }

        static bool Vivo(int pid) { try { using (Process.GetProcessById(pid)) return true; } catch { return false; } }

        static string Nome(int pid)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    string n = p.ProcessName;
                    return n.Equals("explorer", StringComparison.OrdinalIgnoreCase) || n.Equals("dwm", StringComparison.OrdinalIgnoreCase) ? null : n;
                }
            }
            catch { return null; }
        }

        // =====================================================================================
        // Começar / parar
        // =====================================================================================
        void Alternar()
        {
            if (calculando) return;
            bool m; lock (trava) m = medindo;
            if (m) Parar(null); else Comecar();
        }

        void Comecar()
        {
            int pid; string nome; lock (trava) { pid = alvo; nome = alvoNome; }
            if (pid == 0)
            {
                lStatus.Text = "Ainda não achei o jogo: deixe ele aberto na tela por uns 3 segundos.";
                Bipe(300, 300);
                return;
            }
            quadros.Guardar(pid);
            lock (trava) { segundos = new List<Segundo>(); inicio = Stopwatch.GetTimestamp(); medindo = true; }
            bMedir.Text = "■ Parar e ver"; bMedir.BackColor = Vermelho;
            lStatus.Text = $"Medindo {nome}...";
            Bipe(880, 120);
        }

        async void Parar(string motivo)
        {
            List<Segundo> seg; string nome;
            lock (trava) { if (!medindo) return; medindo = false; seg = segundos; nome = alvoNome; }
            calculando = true;
            bMedir.Enabled = false;
            lStatus.Text = "Calculando...";
            Bipe(660, 100, 660, 100);
            string nota = tNota.Text.Trim(); double antes = (double)nAntes.Value;
            Medicao m = null; string erro = null;
            await Task.Run(() =>
            {
                try { m = Fechar(quadros, nome, nota, antes, seg); } catch (Exception ex) { erro = ex.Message; }
            });
            calculando = false;
            if (IsDisposed) return;
            bMedir.Enabled = true; bMedir.Text = "▶ Começar a medir"; bMedir.BackColor = Verde;
            if (m == null) { lStatus.Text = "Não consegui calcular: " + erro; return; }
            Recarregar();
            if (m.Fps > 0 && lista.Items.Count > 0) lista.Items[0].Selected = true; else Mostrar(m);
            lStatus.Text = m.Fps <= 0 ? "Nada foi salvo: o jogo quase não ficou na tela." : motivo != null ? $"Medição salva ({motivo})." : "Medição salva.";
        }

        /// <summary>Espera os últimos quadros chegarem, calcula e salva.</summary>
        static Medicao Fechar(Quadros q, string nome, string nota, double antes, List<Segundo> seg)
        {
            Thread.Sleep(1700); // o Windows entrega os eventos em blocos de até 1 s
            var l = q.Colher();
            var m = Medicao.Calcular(nome, nota, antes, l, seg, Stopwatch.Frequency, Medicao.Limites(nome));
            m.Pc = Medicao.LerPc(nome);
            if (m.Fps > 0) m.Salvar(l, seg, Stopwatch.Frequency);
            return m;
        }

        static void Bipe(params int[] notas) => Task.Run(() => { try { for (int i = 0; i + 1 < notas.Length; i += 2) { Console.Beep(notas[i], notas[i + 1]); Thread.Sleep(60); } } catch { } });

        // =====================================================================================
        // Tela
        // =====================================================================================
        void MostrarJogo()
        {
            string n; lock (trava) n = alvoNome;
            lInfo[0].Text = n ?? "abra o jogo e deixe na tela";
            if (n == null) foreach (var l in lValor) { l.Text = "—"; l.ForeColor = Cinza; }
        }

        void MostrarVivo(double fps, Amostra a, bool naFrente, int seg)
        {
            string P(double v) => double.IsNaN(v) ? "—" : $"{v:0}%";
            Color C(double v, double ruim) => v >= ruim ? Vermelho : Verde;
            string n; lock (trava) n = alvoNome;
            lValor[0].Text = $"{fps:0}"; lValor[0].ForeColor = Verde; lInfo[0].Text = n + (naFrente ? "" : " (fora da tela)");
            lValor[1].Text = P(a.Placa); lValor[1].ForeColor = C(a.Placa, 92); lInfo[1].Text = double.IsNaN(a.Watts) ? "" : $"{a.Watts:0} W · {a.Temp:0} °C{(a.PorCalor ? " · segurando por calor" : "")}";
            lValor[2].Text = P(a.Cpu); lValor[2].ForeColor = C(a.Cpu, 90); lInfo[2].Text = $"tarefa do jogo: {P(a.ThreadJogo)} de 1 núcleo";
            lValor[3].Text = P(a.MemPct); lValor[3].ForeColor = C(a.MemPct, 90); lInfo[3].Text = $"{a.MemGB:0.0} GB · jogo {a.JogoMemGB:0.0} GB";
            if (seg > 0) lStatus.Text = $"Medindo há {TimeSpan.FromSeconds(seg):mm\\:ss}" + (naFrente ? "" : " · pausado: o jogo não está na tela");
        }

        void Recarregar()
        {
            medicoes = Medicao.Carregar();
            lista.BeginUpdate();
            lista.Items.Clear();
            foreach (var m in medicoes)
                lista.Items.Add(new ListViewItem(new[] { $"{m.Quando.Substring(8, 2)}/{m.Quando.Substring(5, 2)} {m.Quando.Substring(11, 5)}", m.Jogo, m.Nota, $"{m.Fps:0}", $"{m.Fps1:0}", $"{m.TravadasMin:0.0}", m.Limite }) { Tag = m, ToolTipText = m.Nota });
            lista.EndUpdate();
        }

        void MostrarSelecao()
        {
            bComparar.Enabled = lista.SelectedItems.Count == 2;
            if (lista.SelectedItems.Count == 1) Mostrar((Medicao)lista.SelectedItems[0].Tag);
        }

        void Mostrar(Medicao m)
        {
            tResultado.Text = m.Resumo();
            tResultado.Select(0, 0);
            grafico.Medicao = m;
            grafico.Invalidate();
            bCopiar.Enabled = true;
        }

        void Comparar()
        {
            if (lista.SelectedItems.Count != 2) return;
            tResultado.Text = Medicao.Comparar((Medicao)lista.SelectedItems[0].Tag, (Medicao)lista.SelectedItems[1].Tag);
            bCopiar.Enabled = true;
        }

        /// <summary>FPS por segundo; os traços vermelhos embaixo são os segundos com travada.</summary>
        class Grafico : Control
        {
            public Medicao Medicao;
            public Grafico() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Color.White; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(214, 230, 218))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                using (var f = new Font("Segoe UI", 8.5f))
                using (var br = new SolidBrush(Cinza))
                {
                    var v = Medicao?.FpsPorSegundo;
                    if (v == null || v.Count < 2) { g.DrawString("O gráfico do FPS aparece aqui depois da medição.", f, br, 12, 10); return; }
                    int esq = 44, dir = 12, cima = 24, baixo = 16;
                    float w = Width - esq - dir, h = Height - cima - baixo;
                    double max = Math.Max(30, Math.Ceiling(v.Max() * 1.1 / 10) * 10);
                    float X(int i) => esq + w * i / (v.Count - 1);
                    float Y(double y) => cima + h - (float)(y / max) * h;
                    using (var pen = new Pen(Color.FromArgb(230, 238, 232)))
                        for (int k = 0; k <= 2; k++) { float y = Y(max * k / 2); g.DrawLine(pen, esq, y, Width - dir, y); g.DrawString($"{max * k / 2:0}", f, br, 8, y - 8); }
                    g.DrawString("FPS por segundo · traço vermelho = segundo com travada", f, br, esq, 5);
                    using (var pen = new Pen(Vermelho, 2f))
                        for (int i = 0; i < v.Count && i < Medicao.TravadasPorSegundo.Count; i++)
                            if (Medicao.TravadasPorSegundo[i] > 0) g.DrawLine(pen, X(i), Height - baixo + 2, X(i), Height - 4);
                    using (var pen = new Pen(Verde, 1.8f)) g.DrawLines(pen, v.Select((y, i) => new PointF(X(i), Y(y))).ToArray());
                }
            }
        }

        // =====================================================================================
        // Entrada
        // =====================================================================================
        /// <summary>--medidor abre a janela. Para testes: --medidor --segundos N --pid P --saida arq (sem tela).</summary>
        public static int Rodar(string[] args)
        {
            string Arg(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            if (Arg("--segundos") != null) return SemTela(int.Parse(Arg("--segundos")), int.Parse(Arg("--pid")), Arg("--saida"));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new JanelaMedidor());
            return 0;
        }

        static int SemTela(int n, int pid, string saida)
        {
            string txt; int cod = 0;
            try
            {
                string nome = Nome(pid) ?? throw new Exception("processo não encontrado");
                using (var q = new Quadros())
                using (var s = new Sensores(pid))
                {
                    q.Iniciar();
                    q.Guardar(pid);
                    var seg = new List<Segundo>();
                    long antes = Stopwatch.GetTimestamp();
                    var custo = Stopwatch.StartNew(); custo.Reset();
                    for (int i = 0; i < n; i++)
                    {
                        Thread.Sleep(1000);
                        long agora = Stopwatch.GetTimestamp();
                        custo.Start(); var a = s.Ler(); custo.Stop();
                        seg.Add(new Segundo { Ini = antes, Fim = agora, Frente = true, A = a });
                        antes = agora;
                    }
                    var m = Fechar(q, nome, "teste sem tela", 0, seg);
                    txt = m.Resumo() + $"\r\n\r\n[leitura dos sensores: {custo.Elapsed.TotalMilliseconds / n:0} ms por segundo]";
                }
            }
            catch (Exception ex) { txt = "ERRO: " + ex; cod = 1; }
            if (saida != null) File.WriteAllText(saida, txt, new UTF8Encoding(true)); else Console.WriteLine(txt);
            return cod;
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    }
}
