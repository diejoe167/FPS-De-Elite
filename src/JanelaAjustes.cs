using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OtimizaPC
{
    /// <summary>Janela "Ajustes recomendados": marcar, aplicar (com backup + ponto de restauração) e desfazer.</summary>
    class JanelaAjustes : Form
    {
        List<Ajuste> cat;
        readonly Func<List<Ajuste>> recarregar;
        readonly bool admin;
        readonly ListView lista = new ListView();
        readonly TextBox explica = new TextBox();
        readonly Label status = new Label();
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
            ClientSize = new Size(1080, 680);
            MinimumSize = new Size(800, 500);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BackColor = Color.FromArgb(246, 247, 251);
            var topo = new Label
            {
                Dock = DockStyle.Top, Height = admin ? 78 : 100, Padding = new Padding(18, 12, 18, 8),
                BackColor = Color.FromArgb(28, 24, 64), ForeColor = Color.FromArgb(228, 230, 245),
                Text = $"⚡ {Program.Nome} — Ajustes recomendados\n" + "Marque o que você quer que o programa mude e clique em \"Aplicar selecionados\". Antes de mudar, ele cria um ponto de restauração do Windows " +
                       "e guarda como estava cada item: o botão \"Desfazer tudo\" volta exatamente ao que era. Clique numa linha para ver a explicação." +
                       (admin ? "" : "\nSem administrador: os itens de energia, memória e do sistema vão falhar."),
            };

            lista.Dock = DockStyle.Fill;
            lista.BorderStyle = BorderStyle.None;
            lista.SmallImageList = new ImageList { ImageSize = new Size(1, 28) }; // linhas mais altas
            lista.View = View.Details;
            lista.CheckBoxes = true;
            lista.FullRowSelect = true;
            lista.HideSelection = false;
            lista.ShowItemToolTips = true;
            lista.Columns.Add("Ajuste", 480);
            lista.Columns.Add("Agora", 170);
            lista.Columns.Add("Vai ficar", 150);
            lista.Columns.Add("Resultado", 250);
            lista.SelectedIndexChanged += (s, e) => MostrarExplicacao();
            lista.ItemCheck += (s, e) => { if (ocupado) e.NewValue = e.CurrentValue; };
            lista.ItemChecked += (s, e) => AtualizarBotoes();

            explica.Dock = DockStyle.Bottom;
            explica.Multiline = true;
            explica.ReadOnly = true;
            explica.Height = 84;
            explica.ScrollBars = ScrollBars.Vertical;
            explica.BackColor = Color.FromArgb(238, 240, 250);
            explica.BorderStyle = BorderStyle.None;
            explica.Padding = new Padding(10);

            var baixo = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(8) };
            var botoes = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
            Botao(bFechar, "Fechar", (s, e) => Close());
            Botao(bDesfazer, "Desfazer tudo", async (s, e) => await Desfazer());
            Botao(bAplicar, "Aplicar selecionados", async (s, e) => await Aplicar());
            bAplicar.Font = new Font(Font, FontStyle.Bold);
            foreach (var b in new[] { bFechar, bDesfazer, bAplicar, bLimpar, bMarcar })
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Color.FromArgb(200, 204, 220);
                b.BackColor = Color.White;
            }
            bAplicar.BackColor = Color.FromArgb(124, 92, 255);
            bAplicar.ForeColor = Color.White;
            bAplicar.FlatAppearance.BorderColor = Color.FromArgb(104, 72, 235);
            Botao(bLimpar, "Desmarcar tudo", (s, e) => Marcar(_ => false));
            Botao(bMarcar, "Marcar recomendados", (s, e) => Marcar(a => a.Marcado));
            botoes.Controls.AddRange(new Control[] { bFechar, bDesfazer, bAplicar, bLimpar, bMarcar });
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            baixo.Controls.Add(status);
            baixo.Controls.Add(botoes);

            Controls.Add(lista);
            Controls.Add(explica);
            Controls.Add(baixo);
            Controls.Add(topo);

            Preencher();
        }

        void Botao(Button b, string texto, EventHandler clique)
        {
            b.Text = texto;
            b.AutoSize = true;
            b.Height = 34;
            b.Padding = new Padding(8, 2, 8, 2);
            b.Margin = new Padding(6, 0, 0, 0);
            b.Click += clique;
        }

        /// <summary>Mostra só o que vale a pena (Precisa) e o que já foi mexido (tem Resultado).</summary>
        void Preencher()
        {
            lista.BeginUpdate();
            lista.Items.Clear();
            lista.Groups.Clear();
            var mostrar = cat.Where(a => a.Precisa || a.Resultado != null).ToList();
            foreach (var grupo in mostrar.Select(a => a.Grupo).Distinct())
            {
                var g = new ListViewGroup(grupo, grupo);
                lista.Groups.Add(g);
                foreach (var a in mostrar.Where(x => x.Grupo == grupo))
                {
                    var it = new ListViewItem(new[] { a.Titulo + (a.Reiniciar ? " (reiniciar)" : ""), a.Atual ?? "", a.Alvo ?? "", a.Resultado ?? "" }, g)
                    {
                        Tag = a, Checked = a.Precisa && a.Marcado, ToolTipText = a.Explica,
                    };
                    lista.Items.Add(it);
                }
            }
            lista.EndUpdate();
            if (mostrar.Count == 0)
                status.Text = "Nada para ajustar: tudo o que o programa sabe mudar sozinho já está como recomendado. 👍";
            else
                status.Text = $"{mostrar.Count(a => a.Precisa)} ajuste(s) sugerido(s). Os marcados são os recomendados; os outros dependem de você.";
            AtualizarBotoes();
        }

        void Marcar(Func<Ajuste, bool> f)
        {
            foreach (ListViewItem it in lista.Items) it.Checked = ((Ajuste)it.Tag).Precisa && f((Ajuste)it.Tag);
        }

        void MostrarExplicacao()
        {
            if (lista.SelectedItems.Count == 0) return;
            var a = (Ajuste)lista.SelectedItems[0].Tag;
            explica.Text = a.Explica +
                (a.Reiniciar ? "\r\n• Vale depois de reiniciar o PC." : "") +
                (a.SemDesfazer ? "\r\n• Este não tem desfazer." : "") +
                (a.Admin && !admin ? "\r\n• Precisa de administrador." : "");
        }

        void AtualizarBotoes()
        {
            int marcados = lista.CheckedItems.Count;
            bAplicar.Enabled = !ocupado && marcados > 0;
            bAplicar.Text = marcados > 0 ? $"Aplicar selecionados ({marcados})" : "Aplicar selecionados";
            int guardados = Ajustes.QuantosGuardados();
            bDesfazer.Enabled = !ocupado && guardados > 0;
            bDesfazer.Text = guardados > 0 ? $"Desfazer tudo ({guardados})" : "Desfazer tudo";
            bMarcar.Enabled = bLimpar.Enabled = bFechar.Enabled = !ocupado;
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
                foreach (ListViewItem it in lista.Items)
                    if (it.Tag == a)
                    {
                        it.SubItems[1].Text = a.Atual ?? "";
                        it.SubItems[3].Text = a.Resultado ?? "";
                        it.ForeColor = a.Resultado != null && a.Resultado.StartsWith("✖") ? Color.Firebrick : a.Resultado != null && a.Resultado.StartsWith("✔") ? Color.DarkGreen : SystemColors.WindowText;
                        if (a.Resultado != null && a.Resultado.StartsWith("✔")) it.Checked = false;
                        it.EnsureVisible();
                    }
            }));
        }

        async Task Aplicar()
        {
            var sel = lista.CheckedItems.Cast<ListViewItem>().Select(i => (Ajuste)i.Tag).ToList();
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
            status.Text = $"{ok} de {sel.Count} aplicado(s)" + (falha > 0 ? $", {falha} com problema (veja a coluna Resultado)" : "") + (ponto.Length > 0 ? " · " + ponto : "") +
                          $" · backup em {Ajustes.ArqBackup}";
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
                // mantém o que a janela já mostrava, para a tela não "pular"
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
            status.Text = $"{log.Count - falhas} item(ns) voltaram ao que eram" + (falhas > 0 ? $", {falhas} com problema" : "") +
                          (log.Any(x => x.Contains("paginação")) ? " · reinicie o PC para a paginação voltar" : "");
            if (falhas > 0) MessageBox.Show(this, string.Join("\n", log), "Desfazer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
