using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>Janela "Ajustes recomendados": cartões com chave liga/desliga, aplicar (backup + ponto de restauração) e desfazer.</summary>
    class JanelaAjustes : Form
    {
        static readonly Color Mata = Color.FromArgb(12, 38, 24), Verde = Color.FromArgb(22, 163, 74), VerdeEsc = Color.FromArgb(21, 128, 61),
            Fundo = Color.FromArgb(242, 247, 243), Borda = Color.FromArgb(214, 230, 218), Texto = Color.FromArgb(28, 36, 32), Cinza = Color.FromArgb(96, 112, 102);

        List<Ajuste> cat;
        readonly Func<List<Ajuste>> recarregar;
        readonly bool admin;
        readonly FlowLayoutPanel area = new FlowLayoutPanel();
        readonly List<LinhaAjuste> linhas = new List<LinhaAjuste>();
        readonly Label status = new Label();
        readonly Label pSug = Pilula(), pMarc = Pilula(), pGuard = Pilula();
        readonly Button bAplicar = new Button(), bDesfazer = new Button(), bFechar = new Button(), bMarcar = new Button(), bLimpar = new Button();
        bool ocupado;

        public JanelaAjustes(List<Ajuste> catalogo, Func<List<Ajuste>> recarregar, bool admin)
        {
            cat = catalogo;
            this.recarregar = recarregar;
            this.admin = admin;

            Text = $"{Program.Nome} {Program.Versao} — Ajustes recomendados";
            Font = new Font("Segoe UI", 9.75f);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000, 760);
            MinimumSize = new Size(780, 560);
            BackColor = Fundo;
            DoubleBuffered = true;
            try { Icon = Folha.Icone; } catch { }

            // ---------- topo
            var topo = new Panel { Dock = DockStyle.Top, Height = 112, BackColor = Mata };
            var folha = new PictureBox { Image = Folha.Imagem(44, false), Size = new Size(44, 44), Location = new Point(20, 16), BackColor = Color.Transparent };
            var titulo = new Label { Text = "Ajustes recomendados", Font = new Font("Segoe UI Semibold", 18f), ForeColor = Color.White, AutoSize = true, Location = new Point(70, 14), BackColor = Color.Transparent };
            var sub = new Label
            {
                Text = "Ligue o que você quer que o programa mude e clique em Aplicar. Antes, ele cria um ponto de restauração\ne guarda como estava cada item: \"Desfazer tudo\" volta exatamente ao que era.",
                ForeColor = Color.FromArgb(170, 215, 180), AutoSize = true, Location = new Point(73, 56), BackColor = Color.Transparent,
            };
            var pilulas = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.Transparent, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            pilulas.Controls.AddRange(new Control[] { pGuard, pMarc, pSug });
            topo.Controls.AddRange(new Control[] { folha, titulo, sub, pilulas });
            topo.Resize += (s, e) => pilulas.Location = new Point(topo.ClientSize.Width - pilulas.Width - 18, 20);

            Panel faixa = null;
            if (!admin)
            {
                faixa = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.FromArgb(254, 243, 199) };
                faixa.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(18, 0, 0, 0), ForeColor = Color.FromArgb(146, 64, 14),
                    Text = "⚠  Aberto sem administrador: os itens de energia, memória e sistema vão falhar. Abra pelo botão da tela inicial.",
                });
            }

            // ---------- cartões
            area.Dock = DockStyle.Fill;
            area.FlowDirection = FlowDirection.TopDown;
            area.WrapContents = false;
            area.AutoScroll = true;
            area.Padding = new Padding(18, 10, 18, 16);
            area.BackColor = Fundo;
            area.Resize += (s, e) => Larguras();
            area.MouseEnter += (s, e) => area.Focus();

            // ---------- rodapé
            var baixo = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Color.White, Padding = new Padding(16, 14, 16, 14) };
            baixo.Paint += (s, e) => { using (var p = new Pen(Borda)) e.Graphics.DrawLine(p, 0, 0, baixo.Width, 0); };
            var botoes = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false, BackColor = Color.White };
            Botao(bFechar, "← Menu principal", Color.White, Texto, (s, e) => Close());
            Botao(bAplicar, "Aplicar", Verde, Color.White, async (s, e) => await Aplicar());
            bAplicar.Font = new Font("Segoe UI Semibold", 10.5f);
            Botao(bDesfazer, "Desfazer tudo", Color.White, Color.FromArgb(180, 83, 9), async (s, e) => await Desfazer());
            Botao(bLimpar, "Desligar tudo", Color.White, Cinza, (s, e) => Marcar(_ => false));
            Botao(bMarcar, "Só os recomendados", Color.White, Cinza, (s, e) => Marcar(a => a.Marcado));
            botoes.Controls.AddRange(new Control[] { bFechar, bAplicar, bDesfazer, bLimpar, bMarcar });
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.ForeColor = Cinza;
            baixo.Controls.Add(status);
            baixo.Controls.Add(botoes);

            Controls.Add(area);
            Controls.Add(baixo);
            if (faixa != null) Controls.Add(faixa);
            Controls.Add(topo);

            Preencher();
        }

        static Label Pilula() => new Label
        {
            AutoSize = true, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(6, 0, 0, 0),
            BackColor = Color.FromArgb(30, 70, 46), ForeColor = Color.FromArgb(220, 245, 226), Font = new Font("Segoe UI Semibold", 9.5f),
        };

        void Botao(Button b, string texto, Color fundo, Color cor, EventHandler clique)
        {
            b.Text = texto;
            b.AutoSize = true;
            b.Height = 38;
            b.MinimumSize = new Size(0, 38);
            b.Padding = new Padding(12, 0, 12, 0);
            b.Margin = new Padding(8, 0, 0, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = fundo;
            b.ForeColor = cor;
            b.Cursor = Cursors.Hand;
            b.FlatAppearance.BorderColor = fundo == Color.White ? Borda : fundo;
            b.Tag = fundo;
            b.Click += clique;
        }

        static string Icone(string grupo)
        {
            string g = grupo.ToLowerInvariant();
            if (g.Contains("energia")) return "⚡";
            if (g.Contains("limpeza") || g.Contains("cache")) return "🧹";
            if (g.Contains("programas")) return "🚀";
            if (g.Contains("mouse")) return "🖱";
            if (g.Contains("monitor")) return "🖥";
            if (g.Contains("mem") || g.Contains("pagina")) return "💾";
            if (g.Contains("efeito") || g.Contains("visua")) return "✨";
            if (g.Contains("overwatch")) return "🎯";
            if (g.Contains("rede")) return "🌐";
            if (g.Contains("segurança")) return "🛡";
            if (g.Contains("vídeo") || g.Contains("video") || g.Contains("jogo") || g.Contains("windows")) return "🎮";
            return "•";
        }

        /// <summary>Mostra só o que vale a pena (Precisa) e o que já foi mexido (tem Resultado).</summary>
        void Preencher()
        {
            area.SuspendLayout();
            foreach (Control c in area.Controls.Cast<Control>().ToList()) c.Dispose();
            area.Controls.Clear();
            linhas.Clear();
            var mostrar = cat.Where(a => a.Precisa || a.Resultado != null).ToList();
            foreach (var grupo in mostrar.Select(a => a.Grupo).Distinct())
            {
                var itens = mostrar.Where(x => x.Grupo == grupo).ToList();
                area.Controls.Add(new Label
                {
                    Text = $"{Icone(grupo)}  {grupo}   ·  {itens.Count}", AutoSize = false, Height = 40, TextAlign = ContentAlignment.BottomLeft,
                    Font = new Font("Segoe UI Semibold", 11.5f), ForeColor = VerdeEsc, Margin = new Padding(0, 4, 0, 6),
                });
                bool mesma = itens.Count > 1 && itens.All(x => x.Explica == itens[0].Explica);
                if (mesma)
                    area.Controls.Add(new Label
                    {
                        Text = itens[0].Explica, AutoSize = false, Height = 44, ForeColor = Cinza, Margin = new Padding(2, 0, 0, 8),
                    });
                foreach (var a in itens)
                {
                    var l = new LinhaAjuste(a, admin) { Ligado = a.Precisa && a.Marcado, Margin = new Padding(0, 0, 0, 8), SemExplicacao = mesma };
                    l.Mudou += () => AtualizarBotoes();
                    l.PodeMudar = () => !ocupado;
                    linhas.Add(l);
                    area.Controls.Add(l);
                }
            }
            if (mostrar.Count == 0)
                area.Controls.Add(new Label
                {
                    Text = "👍  Nada para ajustar: tudo o que o programa sabe mudar sozinho já está como recomendado.",
                    AutoSize = false, Height = 80, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12f), ForeColor = VerdeEsc,
                });
            Larguras();
            area.ResumeLayout();
            status.Text = mostrar.Count == 0 ? "" : "Os que vêm ligados são os recomendados. Passe o mouse num cartão para ler tudo.";
            AtualizarBotoes();
        }

        void Larguras()
        {
            int w = area.ClientSize.Width - area.Padding.Horizontal - (area.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth);
            if (w < 300) return;
            area.SuspendLayout();
            foreach (Control c in area.Controls)
            {
                c.Width = w;
                if (c is LinhaAjuste l) l.Medir();
                else if (c is Label lb && lb.ForeColor == Cinza)
                    lb.Height = TextRenderer.MeasureText(lb.Text, lb.Font, new Size(w, 1000), TextFormatFlags.WordBreak).Height + 4;
            }
            area.ResumeLayout();
        }

        void Marcar(Func<Ajuste, bool> f)
        {
            foreach (var l in linhas) l.Ligado = l.A.Precisa && f(l.A);
            AtualizarBotoes();
        }

        void AtualizarBotoes()
        {
            int marcados = linhas.Count(l => l.Ligado);
            int guardados = Ajustes.QuantosGuardados();
            bAplicar.Enabled = !ocupado && marcados > 0;
            bAplicar.Text = marcados > 0 ? $"Aplicar {marcados} ajuste{(marcados > 1 ? "s" : "")}" : "Aplicar";
            bDesfazer.Enabled = !ocupado && guardados > 0;
            bDesfazer.Text = guardados > 0 ? $"Desfazer tudo ({guardados})" : "Desfazer tudo";
            bMarcar.Enabled = bLimpar.Enabled = bFechar.Enabled = !ocupado;
            foreach (var b in new[] { bAplicar, bDesfazer, bMarcar, bLimpar, bFechar })
            {
                var f = (Color)b.Tag;
                b.BackColor = b.Enabled ? f : (f == Color.White ? Color.White : Color.FromArgb(190, 206, 196));
            }
            pSug.Text = $"{linhas.Count(l => l.A.Precisa)} sugeridos";
            pMarc.Text = marcados == 1 ? "1 ligado" : $"{marcados} ligados";
            pGuard.Text = $"{guardados} para desfazer";
            pMarc.BackColor = marcados > 0 ? Verde : Color.FromArgb(30, 70, 46);
        }

        void Ocupado(bool sim)
        {
            ocupado = sim;
            UseWaitCursor = sim;
            AtualizarBotoes();
        }

        void Status(string s)
        {
            if (InvokeRequired) BeginInvoke(new Action(() => status.Text = s));
            else status.Text = s;
        }

        void AtualizarLinha(Ajuste a)
        {
            BeginInvoke(new Action(() =>
            {
                var l = linhas.FirstOrDefault(x => x.A == a);
                if (l == null) return;
                if (a.Resultado != null && a.Resultado.StartsWith("✔")) l.Ligado = false;
                l.Medir();
                l.Invalidate();
                area.ScrollControlIntoView(l);
                AtualizarBotoes();
            }));
        }

        async Task Aplicar()
        {
            var sel = linhas.Where(l => l.Ligado).Select(l => l.A).ToList();
            // Na ordem do catálogo (ex.: o plano de energia antes do estado mínimo do processador)
            sel = cat.Where(sel.Contains).ToList();
            bool reiniciar = sel.Any(a => a.Reiniciar);
            var r = MessageBox.Show(this,
                $"Aplicar {sel.Count} ajuste(s)?\n\nAntes, o programa cria um ponto de restauração e guarda como estava cada item (dá para voltar com \"Desfazer tudo\")." +
                (reiniciar ? "\n\nAlguns só valem depois de reiniciar o PC." : "") +
                (sel.Any(a => a.Id == "ow_textura") ? "\n\nFeche o Overwatch antes." : ""),
                "Aplicar ajustes", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (r != DialogResult.OK) return;

            Ocupado(true);
            string ponto = "";
            await Task.Run(() =>
            {
                if (admin && sel.Any(a => !a.SemDesfazer))
                {
                    Status("Criando ponto de restauração do Windows... (pode levar até 1 minuto)");
                    ponto = Ajustes.PontoDeRestauracao();
                }
                Ajustes.Aplicar(sel, a => { Status("Aplicando: " + a.Titulo); AtualizarLinha(a); });
            });
            Ocupado(false);

            int ok = sel.Count(a => a.Resultado != null && a.Resultado.StartsWith("✔"));
            int falha = sel.Count - ok;
            status.Text = $"✔ {ok} de {sel.Count} aplicado(s)" + (falha > 0 ? $" · {falha} com problema (veja em vermelho)" : "") + (ponto.Length > 0 ? " · " + ponto : "");
            if (reiniciar && sel.Any(a => a.Reiniciar && a.Resultado != null && a.Resultado.StartsWith("✔")) &&
                MessageBox.Show(this, "Alguns ajustes só valem depois de reiniciar. Reiniciar o PC agora?\n(Salve o que estiver aberto antes.)", "Reiniciar",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
            }
        }

        async Task Desfazer()
        {
            int n = Ajustes.QuantosGuardados();
            if (MessageBox.Show(this, $"Voltar {n} ajuste(s) para como estavam antes dos ajustes?\n\n(O cache de shaders apagado não volta, mas ele se refaz sozinho.)",
                    "Desfazer tudo", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Ocupado(true);
            List<string> log = null;
            await Task.Run(() =>
            {
                var todos = recarregar();
                foreach (var a in todos)
                {
                    var velho = cat.FirstOrDefault(x => x.Id == a.Id);
                    if (velho != null) a.Precisa = velho.Precisa || a.Precisa;
                }
                log = Ajustes.Desfazer(todos, t => Status("Voltando: " + t));
                cat = todos;
            });
            Ocupado(false);
            Preencher();
            int falhas = log.Count(x => x.StartsWith("✖"));
            status.Text = $"↩ {log.Count - falhas} item(ns) voltaram ao que eram" + (falhas > 0 ? $", {falhas} com problema" : "") +
                          (log.Any(x => x.Contains("paginação")) ? " · reinicie o PC para a paginação voltar" : "");
            if (falhas > 0) MessageBox.Show(this, string.Join("\n", log), "Desfazer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Um ajuste desenhado como cartão: chave liga/desliga, título, etiquetas, explicação, "agora → vai ficar" e resultado.</summary>
    class LinhaAjuste : Control
    {
        public readonly Ajuste A;
        readonly bool admin;
        bool ligado, sobre;
        public bool SemExplicacao;
        public event Action Mudou;
        public Func<bool> PodeMudar = () => true;
        readonly ToolTip dica = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400 };

        static readonly Font FTit = new Font("Segoe UI Semibold", 10.5f), FTxt = new Font("Segoe UI", 9.25f), FChip = new Font("Segoe UI", 8.75f), FRes = new Font("Segoe UI Semibold", 9.25f);
        const int Esq = 78, Dir = 330;

        public LinhaAjuste(Ajuste a, bool admin)
        {
            A = a;
            this.admin = admin;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = a.Precisa ? Cursors.Hand : Cursors.Default;
            dica.SetToolTip(this, Quebrar(a.Explica, 90));
        }

        static string Quebrar(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var linhas = new List<string>(); var atual = "";
            foreach (var p in s.Split(' '))
            {
                if ((atual + " " + p).Length > n && atual.Length > 0) { linhas.Add(atual); atual = p; }
                else atual = atual.Length == 0 ? p : atual + " " + p;
            }
            linhas.Add(atual);
            return string.Join("\n", linhas);
        }

        public bool Ligado
        {
            get => ligado;
            set { if (ligado != value) { ligado = value; Invalidate(); } }
        }

        string Explicacao => SemExplicacao ? "" : A.Explica + (A.Reiniciar ? " Vale depois de reiniciar o PC." : "");

        public void Medir()
        {
            int wTxt = Math.Max(200, Width - Esq - Dir);
            int hTxt = string.IsNullOrEmpty(Explicacao) ? 0 : TextRenderer.MeasureText(Explicacao, FTxt, new Size(wTxt, 10000), TextFormatFlags.WordBreak).Height;
            hTxt = Math.Min(hTxt, 3 * FTxt.Height + 2); // até 3 linhas; o resto fica na dica
            int h = 14 + FTit.Height + 6 + hTxt + (A.Resultado != null ? 26 : 0) + 14;
            Height = Math.Max(SemExplicacao ? 64 : 70, h);
        }

        protected override void OnMouseEnter(EventArgs e) { sobre = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { sobre = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (!A.Precisa || !PodeMudar()) return;
            if (!Ligado && A.Aviso != null &&
                MessageBox.Show(FindForm(), A.Aviso, "Tem certeza?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Ligado = !Ligado;
            Mudou?.Invoke();
        }

        static GraphicsPath Redondo(RectangleF r, float raio)
        {
            var p = new GraphicsPath();
            float d = Math.Min(raio * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        int Chip(Graphics g, string texto, int x, int y, Color fundo, Color cor, int max = 140)
        {
            var tam = TextRenderer.MeasureText(texto, FChip);
            int w = Math.Min(max, tam.Width + 14), h = FChip.Height + 8;
            using (var p = Redondo(new RectangleF(x, y, w, h), h / 2f))
            using (var b = new SolidBrush(fundo)) g.FillPath(b, p);
            TextRenderer.DrawText(g, texto, FChip, new Rectangle(x + 6, y, w - 12, h), cor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter);
            return w;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.White);
            bool ok = A.Resultado != null && A.Resultado.StartsWith("✔"), erro = A.Resultado != null && A.Resultado.StartsWith("✖");
            var corBorda = ligado ? Color.FromArgb(22, 163, 74) : sobre && A.Precisa ? Color.FromArgb(160, 200, 172) : Color.FromArgb(214, 230, 218);
            using (var p = Redondo(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 10))
            {
                using (var b = new SolidBrush(ligado ? Color.FromArgb(247, 253, 248) : Color.White)) g.FillPath(b, p);
                using (var pen = new Pen(corBorda, ligado ? 1.6f : 1f)) g.DrawPath(pen, p);
            }

            // chave liga/desliga
            int ty = 14 + (FTit.Height - 24) / 2;
            if (A.Precisa)
            {
                var r = new RectangleF(20, ty, 42, 24);
                using (var p = Redondo(r, 12))
                using (var b = new SolidBrush(ligado ? Color.FromArgb(22, 163, 74) : Color.FromArgb(203, 213, 207))) g.FillPath(b, p);
                float kx = ligado ? r.Right - 21 : r.X + 3;
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, r.Y + 3, 18, 18);
            }
            else
            {
                using (var b = new SolidBrush(ok ? Color.FromArgb(22, 163, 74) : Color.FromArgb(203, 213, 207))) g.FillEllipse(b, 30, ty + 2, 20, 20);
                TextRenderer.DrawText(g, "✓", FRes, new Rectangle(30, ty + 2, 20, 20), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            // título + etiquetas
            int wTxt = Math.Max(200, Width - Esq - Dir);
            var tamTit = TextRenderer.MeasureText(A.Titulo, FTit);
            int wTit = Math.Min(tamTit.Width, wTxt);
            TextRenderer.DrawText(g, A.Titulo, FTit, new Rectangle(Esq, 14, wTit, FTit.Height + 2), Color.FromArgb(28, 36, 32), TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            int cx = Esq + wTit + 8, cy = 14 + (FTit.Height - FChip.Height - 8) / 2;
            if (A.Reiniciar && cx < Width - Dir) cx += Chip(g, "reiniciar", cx, cy, Color.FromArgb(254, 243, 199), Color.FromArgb(146, 64, 14)) + 5;
            if (A.Admin && !admin && cx < Width - Dir) cx += Chip(g, "admin", cx, cy, Color.FromArgb(224, 231, 255), Color.FromArgb(55, 65, 140)) + 5;
            if (A.SemDesfazer && cx < Width - Dir) cx += Chip(g, "sem desfazer", cx, cy, Color.FromArgb(254, 226, 226), Color.FromArgb(153, 27, 27)) + 5;

            // explicação (até 3 linhas)
            int yTxt = 14 + FTit.Height + 6;
            int hMax = 3 * FTxt.Height + 2;
            TextRenderer.DrawText(g, Explicacao ?? "", FTxt, new Rectangle(Esq, yTxt, wTxt, hMax), Color.FromArgb(96, 112, 102),
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl);

            // agora → vai ficar
            int rx = Width - Dir + 24, ry = 14;
            TextRenderer.DrawText(g, "AGORA", FChip, new Point(rx, ry), Color.FromArgb(140, 152, 145));
            TextRenderer.DrawText(g, "VAI FICAR", FChip, new Point(rx + 160, ry), Color.FromArgb(140, 152, 145));
            int chy = ry + FChip.Height + 4;
            Chip(g, string.IsNullOrEmpty(A.Atual) ? "—" : A.Atual, rx, chy, Color.FromArgb(238, 241, 239), Color.FromArgb(70, 80, 75), 140);
            TextRenderer.DrawText(g, "→", FTit, new Rectangle(rx + 140, chy, 20, FChip.Height + 8), Color.FromArgb(150, 165, 156), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Chip(g, string.IsNullOrEmpty(A.Alvo) ? "—" : A.Alvo, rx + 160, chy, Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61), 140);

            // resultado
            if (A.Resultado != null)
            {
                var cor = ok ? Color.FromArgb(21, 128, 61) : erro ? Color.FromArgb(185, 28, 28) : Color.FromArgb(96, 112, 102);
                TextRenderer.DrawText(g, A.Resultado, FRes, new Rectangle(Esq, Height - 14 - 22, Width - Esq - 20, 22), cor, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            }
        }
    }
}
