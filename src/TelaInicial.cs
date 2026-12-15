using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>Tela inicial: Diagnóstico, Ajustes recomendados, Modo Games e Voltar do Modo Games.</summary>
    class TelaInicial : Form
    {
        static readonly Color Escuro = Color.FromArgb(12, 38, 24), Roxo = Color.FromArgb(22, 163, 74), Fundo = Color.FromArgb(242, 247, 243);
        readonly Label pilula = new Label();
        readonly Label status = new Label();
        readonly ProgressBar barra = new ProgressBar();
        readonly LinkLabel abrir = new LinkLabel();
        Button bDiag, bAjustes, bModo, bVolta, bServ, bReg, bMed;
        string ultimoRelatorio;
        bool ocupado;

        readonly bool acabouDeAtualizar;

        public TelaInicial(bool atualizado = false)
        {
            acabouDeAtualizar = atualizado;
            Text = $"{Program.Nome} {Program.Versao}";
            Font = new Font("Segoe UI", 10f);
            BackColor = Fundo;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(940, 820);
            MinimumSize = new Size(940, 820);
            try { Icon = Folha.Icone; } catch { }

            // ---------- topo
            var topo = new Panel { Dock = DockStyle.Top, Height = 112, BackColor = Escuro, Padding = new Padding(24, 18, 24, 12) };
            var folha = new PictureBox { Image = Folha.Imagem(48, false), Size = new Size(48, 48), Location = new Point(20, 12), BackColor = Color.Transparent };
            var titulo = new Label { Text = Program.Nome, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Color.White, AutoSize = true, Location = new Point(70, 16), BackColor = Color.Transparent };
            var sub = new Label
            {
                Text = $"por {Program.Criador} · versão {Program.Versao} · deixa o PC mais leve para jogar, com desfazer em tudo",
                ForeColor = Color.FromArgb(170, 215, 180), AutoSize = true, Location = new Point(74, 62), BackColor = Color.Transparent,
            };
            pilula.AutoSize = true;
            pilula.Padding = new Padding(10, 4, 10, 4);
            pilula.Font = new Font("Segoe UI Semibold", 9.5f);
            pilula.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            topo.Controls.AddRange(new Control[] { folha, titulo, sub, pilula });
            topo.Resize += (s, e) => pilula.Location = new Point(topo.ClientSize.Width - pilula.Width - 24, 24);

            // ---------- cartões
            var grade = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(16, 14, 16, 6), BackColor = Fundo };
            grade.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grade.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grade.RowStyles.Add(new RowStyle(SizeType.Percent, 31));
            grade.RowStyles.Add(new RowStyle(SizeType.Percent, 31));
            grade.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            grade.Controls.Add(Cartao("🔍  Diagnóstico", "Lê o PC inteiro (memória, placa de vídeo, monitor, energia, Windows, Overwatch…) e abre um relatório com o que mais vale a pena mudar e como. Só lê: não muda nada.",
                "Fazer diagnóstico", Color.FromArgb(13, 148, 136), out bDiag, async (s, e) => await Diagnostico()), 0, 0);
            grade.Controls.Add(Cartao("⚙️  Ajustes recomendados", "Você escolhe o que o programa muda sozinho (energia, monitor, mouse, paginação, cache, programas que abrem com o Windows…). Cria ponto de restauração e tem \"Desfazer tudo\".",
                "Abrir ajustes", Roxo, out bAjustes, (s, e) => Elevado("--ajustes", "ajustes")), 1, 0);
            grade.Controls.Add(Cartao("🎮  Modo Games", "Antes de jogar: energia no máximo, prioridade para o jogo, mouse sem aceleração e Windows Update pausado. Não mexe em Discord, clipes da NVIDIA, Spotify nem antivírus.",
                "Ligar Modo Games", Color.FromArgb(101, 163, 13), out bModo, (s, e) => Elevado("--modo-games", "Modo Games")), 0, 1);
            grade.Controls.Add(Cartao("↩️  Voltar do Modo Games", "Depois de jogar: volta cada item exatamente ao que estava antes de ligar o Modo Games (plano de energia, prioridades, mouse, serviços do Windows).",
                "Voltar ao normal", Color.FromArgb(217, 119, 6), out bVolta, (s, e) => Elevado("--volta-modo-games", "Voltar do Modo Games")), 1, 1);
            var tres = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0), BackColor = Fundo };
            for (int i = 0; i < 3; i++) tres.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            grade.Controls.Add(tres, 0, 2);
            grade.SetColumnSpan(tres, 2);
            tres.Controls.Add(Cartao("🌎  Servidor do OW", "Escolha onde jogar vendo o ping de cada região; as outras ficam bloqueadas só para o Overwatch.",
                "Escolher servidor", Color.FromArgb(21, 128, 61), out bServ, (s, e) => Elevado("--servidores", "servidores")), 0, 0);
            tres.Controls.Add(Cartao("📍  Registrador de quedas", "Deixe aberto enquanto joga. Caiu? Um atalho de teclado marca o momento e ele diz se foi sua casa, a operadora ou a Blizzard.",
                "Abrir registrador", Color.FromArgb(220, 38, 38), out bReg, (s, e) => AbrirRegistrador()), 1, 0);
            tres.Controls.Add(Cartao("📈  Medidor de engasgos", "FPS caiu ou trava? Grava cada quadro da partida e diz se quem segura é a placa, o processador ou o próprio jogo.",
                "Medir o jogo", Color.FromArgb(37, 99, 235), out bMed, (s, e) => Elevado("--medidor", "medidor")), 2, 0);

            // ---------- rodapé
            var baixo = new Panel { Dock = DockStyle.Bottom, Height = 62, Padding = new Padding(20, 6, 20, 10), BackColor = Fundo };
            barra.Dock = DockStyle.Top;
            barra.Height = 8;
            barra.Visible = false;
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.ForeColor = Color.FromArgb(70, 100, 80);
            status.Text = "Escolha o que fazer. Os botões de ajuste pedem permissão de administrador (o Windows pergunta).";
            abrir.Dock = DockStyle.Right;
            abrir.AutoSize = true;
            abrir.TextAlign = ContentAlignment.MiddleRight;
            abrir.Text = "Abrir o último relatório";
            abrir.Visible = false;
            abrir.LinkClicked += (s, e) => { try { Process.Start(ultimoRelatorio); } catch { } };
            baixo.Controls.Add(status);
            baixo.Controls.Add(abrir);
            baixo.Controls.Add(barra);

            Controls.Add(grade);
            Controls.Add(baixo);
            Controls.Add(topo);
            AtualizarModo();
        }

        Control Cartao(string titulo, string texto, string botao, Color cor, out Button b, EventHandler clique)
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(8), BackColor = Color.White, Padding = new Padding(20, 16, 18, 16) };
            p.Paint += (s, e) =>
            {
                using (var br = new SolidBrush(cor)) e.Graphics.FillRectangle(br, 0, 0, 5, p.Height);
                using (var pen = new Pen(Color.FromArgb(214, 230, 218))) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            var t = new Label { Text = titulo, Font = new Font("Segoe UI Semibold", 13f), Dock = DockStyle.Top, Height = 34, ForeColor = Color.FromArgb(30, 32, 48) };
            var d = new Label { Text = texto, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(75, 95, 82), Padding = new Padding(0, 2, 0, 0) };
            b = new Button
            {
                Text = botao, Dock = DockStyle.Bottom, Height = 40, FlatStyle = FlatStyle.Flat, BackColor = cor, ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand,
            };
            b.FlatAppearance.BorderSize = 0;
            b.Tag = cor;
            b.Click += clique;
            p.Controls.Add(d);
            p.Controls.Add(b);
            p.Controls.Add(t);
            return p;
        }

        void AtualizarModo()
        {
            bool ligado = Ajustes.ModoGamesLigado;
            pilula.Text = ligado ? "🎮 Modo Games: LIGADO" : "Modo Games: desligado";
            pilula.BackColor = ligado ? Color.FromArgb(101, 163, 13) : Color.FromArgb(34, 70, 46);
            pilula.ForeColor = Color.White;
            pilula.Location = new Point(pilula.Parent?.ClientSize.Width - pilula.Width - 24 ?? 600, 24);
            bModo.Enabled = !ocupado && !ligado;
            bVolta.Enabled = !ocupado && ligado;
            bDiag.Enabled = bAjustes.Enabled = bServ.Enabled = bMed.Enabled = !ocupado;
            bReg.Enabled = true;
            foreach (var b in new[] { bDiag, bAjustes, bModo, bVolta, bServ, bReg, bMed })
                b.BackColor = b.Enabled ? (Color)b.Tag : Color.FromArgb(200, 212, 204);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            AtualizarModo();
            VerAtualizacao();
        }

        /// <summary>Procura versão nova em segundo plano. Se a pessoa ainda não começou nada, reabre já atualizado.</summary>
        async void VerAtualizacao()
        {
            string textoInicial = status.Text;
            if (acabouDeAtualizar)
            {
                status.Text = $"✔ Programa atualizado sozinho para a versão {Program.Versao}.";
                await Task.Delay(3000); // dá tempo de a versão antiga fechar
                await Task.Run(() => Atualizador.LimparAntigo());
                return;
            }
            string v = null, det = null;
            var r = await Task.Run(() => { Atualizador.LimparAntigo(); return Atualizador.Atualizar(out v, out det); });
            if (IsDisposed) return;
            bool parado = !ocupado && Visible && WindowState != FormWindowState.Minimized && status.Text == textoInicial;
            if (r == Atualizador.Resultado.Trocado)
            {
                if (parado)
                {
                    try { Atualizador.Reabrir(); Close(); return; } catch { }
                }
                Text += $" · versão {v} pronta (entra na próxima vez que abrir)";
            }
            else if (v != null) // existe versão nova, mas não deu para trocar
            {
                Text += $" · existe a versão {v}";
                if (parado) status.Text = $"Existe a versão {v}, mas não consegui atualizar sozinho ({det}). Baixe em {Atualizador.UrlBaixar}";
            }
        }

        async Task Diagnostico()
        {
            ocupado = true;
            AtualizarModo();
            barra.Visible = true;
            barra.Value = 0;
            string arq = null;
            try
            {
                await Task.Run(() =>
                {
                    arq = Program.Diagnosticar(null, (i, n, nome) => BeginInvoke(new Action(() =>
                    {
                        barra.Maximum = n;
                        barra.Value = Math.Min(i, n);
                        status.Text = $"Lendo {nome}... ({i}/{n})";
                    }))).arquivo;
                });
                ultimoRelatorio = arq;
                status.Text = $"Relatório salvo na Área de Trabalho: {Path.GetFileName(arq)} — abriu no navegador. Mande esse arquivo para quem vai te ajudar.";
                abrir.Visible = true;
                try { Process.Start(arq); } catch { }
            }
            catch (Exception ex)
            {
                status.Text = "Não consegui terminar o diagnóstico: " + ex.Message;
            }
            finally
            {
                barra.Visible = false;
                ocupado = false;
                AtualizarModo();
            }
        }

        void AbrirRegistrador()
        {
            try
            {
                Process.Start(Application.ExecutablePath, "--registrador");
                status.Text = "Registrador de quedas aberto numa janela própria (pode fechar esta tela; ele continua).";
                WindowState = FormWindowState.Minimized;
            }
            catch (Exception ex) { status.Text = "Não consegui abrir o registrador: " + ex.Message; }
        }

        void Elevado(string args, string oque)
        {
            var p = Program.ComoAdmin(args);
            if (p == null)
            {
                status.Text = $"Sem a permissão de administrador não dá para abrir {oque}. Nada foi alterado.";
                return;
            }
            ocupado = true;
            AtualizarModo();
            status.Text = $"{oque}: aguardando a janela terminar...";
            // Janelas com tela própria: o menu some enquanto elas estão abertas e volta quando fecham ("← Menu principal").
            bool esconder = oque == "ajustes" || oque == "servidores" || oque == "medidor";
            if (esconder) Hide();
            Task.Run(() => { try { p.WaitForExit(); } catch { } }).ContinueWith(_ => BeginInvoke(new Action(() =>
            {
                if (esconder) { Show(); WindowState = FormWindowState.Normal; Activate(); }
                ocupado = false;
                AtualizarModo();
                status.Text = oque == "ajustes" ? "Janela de ajustes fechada." : oque == "servidores" ? "Janela de servidores fechada." : oque == "medidor" ? "Medidor fechado. As medições ficam salvas." : Ajustes.ModoGamesLigado ? "Modo Games ligado. Bom jogo! Depois use \"Voltar ao normal\"." : "Tudo de volta ao normal.";
            })));
        }
    }
}
