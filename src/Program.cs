using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace OtimizaPC
{
    static class Program
    {
        public const string Versao = "0.10.0";
        /// <summary>Nome que aparece nas telas e no relatório (o .exe e o repositório continuam OtimizaPC).</summary>
        public const string Nome = "FPS De Elite";
        public const string Criador = "Noia De Elite";

        /// <summary>
        /// Sem argumentos: abre a tela inicial (Diagnóstico, Ajustes, Modo Games, Voltar do Modo Games).
        /// Linha de comando (para testes): --saida &lt;pasta&gt; --sem-abrir (diagnóstico sem tela) · --ajustes [...] ·
        /// --modo-games · --volta-modo-games [--sem-tela] · --exportar-referencia &lt;arq&gt; [--nome X].
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            if (args.Contains("--ajustes")) return Ajustes.Rodar(args);
            if (args.Contains("--servidores")) return ServidoresOW.Rodar(args);
            if (args.Contains("--registrador")) return Registrador.Rodar();
            if (args.Contains("--medidor")) return JanelaMedidor.Rodar(args);
            int iIco = Array.IndexOf(args, "--gerar-icone");
            if (iIco >= 0 && iIco + 1 < args.Length)
            {
                string arqIco = args[iIco + 1];
                if (arqIco.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) using (var bmp = Folha.Imagem(256)) bmp.Save(arqIco);
                else Folha.GravarIco(arqIco);
                return 0;
            }
            if (args.Contains("--modo-games") || args.Contains("--volta-modo-games")) return ModoGamesElevado(args.Contains("--modo-games"), args.Contains("--sem-tela"));

            if (args.Contains("--atualizar"))
            {
                var r = Atualizador.Atualizar(out string v, out string det);
                Console.WriteLine($"{r} (atual {Versao}{(v != null ? ", publicada " + v : "")}){(det != null ? ": " + det : "")}");
                return r == Atualizador.Resultado.Falhou || r == Atualizador.Resultado.SemPermissao ? 1 : 0;
            }

            // PC modelo: grava as configurações deste PC para embutir no .exe
            int iRef = Array.IndexOf(args, "--exportar-referencia");
            if (iRef >= 0 && iRef + 1 < args.Length)
            {
                int iNome = Array.IndexOf(args, "--nome");
                string nomeRef = iNome >= 0 && iNome + 1 < args.Length ? args[iNome + 1] : "modelo";
                Comparacao.Exportar(args[iRef + 1], nomeRef);
                Console.WriteLine($"PC modelo gravado em {args[iRef + 1]}");
                return 0;
            }

            if (args.Contains("--saida") || args.Contains("--sem-abrir"))
            {
                // Diagnóstico pela linha de comando (sem tela)
                int iSaida = Array.IndexOf(args, "--saida");
                string pasta = iSaida >= 0 && iSaida + 1 < args.Length ? args[iSaida + 1] : null;
                var (arq, c) = Diagnosticar(pasta, (i, n, nome) => Console.WriteLine($"  [{i}/{n}] {nome}"));
                Console.WriteLine($"{c.Achados.Count(a => a.Nivel == Nivel.Problema)} problema(s) e {c.Achados.Count(a => a.Nivel == Nivel.Atencao)} ponto(s) de atenção.");
                Console.WriteLine("Relatório salvo em:\n  " + arq);
                if (!args.Contains("--sem-abrir")) try { Process.Start(arq); } catch { }
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TelaInicial(args.Contains("--atualizado")));
            return 0;
        }

        /// <summary>Roda todas as leituras e grava o relatório. progresso(etapa, total, nome).</summary>
        public static (string arquivo, Contexto c) Diagnosticar(string pasta, Action<int, int, string> progresso)
        {
            if (string.IsNullOrEmpty(pasta)) pasta = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(pasta) || !Directory.Exists(pasta)) pasta = AppDomain.CurrentDomain.BaseDirectory;

            var c = new Contexto();
            // A ordem importa: discos antes da paginação; placa de vídeo antes de monitores/ajustes/Overwatch.
            var etapas = new (string nome, Action<Contexto> fn)[]
            {
                ("sistema", Checks.Sistema),
                ("memória RAM", Checks.Ram),
                ("discos", Checks.Discos),
                ("placa de vídeo", Checks.Gpu),
                ("placa de vídeo ao vivo", Checks.GpuAoVivo),
                ("cache de shaders", Checks.CacheShaders),
                ("arquivo de paginação", Checks.Paginacao),
                ("monitores", Checks.Monitores),
                ("energia", Checks.Energia),
                ("ajustes de jogo do Windows", Checks.AjustesWindows),
                ("segurança × desempenho", Checks.Seguranca),
                ("mouse, Discord e inicialização", Checks.Perifericos),
                ("inicialização", Checks.Inicializacao),
                ("programas abertos", Checks.Processos),
                ("jogos instalados", Checks.Jogos),
                ("placa de vídeo por jogo", Checks.GpuPorJogo),
                ("BIOS", Checks.Bios),
                ("Overwatch", Checks.Overwatch),
                ("internet (teste de ping)", Checks.Rede),
                ("uso agora", Checks.UsoAgora),
                ("comparação com o PC modelo", Comparacao.Comparar),
            };

            for (int i = 0; i < etapas.Length; i++)
            {
                var (nome, fn) = etapas[i];
                progresso?.Invoke(i + 1, etapas.Length, nome);
                try { fn(c); }
                catch (Exception ex) { c.Add(nome, Nivel.Info, Impacto.Nenhum, $"Não consegui ler: {nome}", ex.GetType().Name + ": " + ex.Message); }
            }

            string arq = Path.Combine(pasta, $"Diagnostico_PC_{Limpo(Environment.MachineName)}_{DateTime.Now:yyyy-MM-dd_HH-mm}.html");
            File.WriteAllText(arq, Relatorio.Gerar(c), new UTF8Encoding(true));
            return (arq, c);
        }

        /// <summary>Processo elevado (UAC) que liga ou volta o Modo Games e mostra o resultado.</summary>
        static int ModoGamesElevado(bool ligar, bool semTela)
        {
            string texto;
            if (ligar)
            {
                var itens = Ajustes.LigarModoGames();
                int ok = itens.Count(a => a.Resultado != null && a.Resultado.StartsWith("✔"));
                var falhas = itens.Where(a => a.Resultado != null && a.Resultado.StartsWith("✖")).ToList();
                texto = itens.All(a => a.Resultado == "já estava ligado")
                    ? "O Modo Games já estava ligado."
                    : $"Modo Games LIGADO ({ok} de {itens.Count} itens).\n\n" +
                      string.Join("\n", itens.Select(a => $"{(a.Resultado ?? "").Split(' ')[0]} {a.Titulo}")) +
                      (falhas.Count > 0 ? "\n\nCom problema:\n" + string.Join("\n", falhas.Select(a => $"• {a.Titulo}: {a.Resultado.Substring(2)}")) : "") +
                      "\n\nFeche navegador/vídeos que não estiver usando antes de abrir o jogo. Depois de jogar, use \"Voltar do Modo Games\".";
            }
            else
            {
                var log = Ajustes.VoltarModoGames();
                texto = (log.Count == 1 && log[0].StartsWith("O Modo Games não")) ? log[0]
                    : "Tudo voltou ao que era antes do Modo Games.\n\n" + string.Join("\n", log);
            }
            if (semTela) Console.WriteLine(texto);
            else MessageBox.Show(texto, $"{Nome} — " + (ligar ? "Modo Games" : "Voltar do Modo Games"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        /// <summary>Abre o próprio .exe como administrador (UAC). Devolve o processo, ou null se a pessoa recusou.</summary>
        public static Process ComoAdmin(string args)
        {
            try
            {
                return Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, args) { UseShellExecute = true, Verb = "runas" });
            }
            catch { return null; }
        }

        static string Limpo(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray());
    }
}
