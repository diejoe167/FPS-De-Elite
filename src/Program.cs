using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace OtimizaPC
{
    static class Program
    {
        public const string Versao = "0.5.0";

        /// <summary>
        /// Uso: OtimizaPC.exe [--saida &lt;pasta&gt;] [--sem-abrir]
        /// Lê o PC, grava Diagnostico_PC_&lt;nome&gt;_&lt;data&gt;.html na Área de Trabalho e abre no navegador.
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            // Modo do PC de referência: grava as configurações deste PC para embutir no .exe
            int iRef = Array.IndexOf(args, "--exportar-referencia");
            if (iRef >= 0 && iRef + 1 < args.Length)
            {
                int iNome = Array.IndexOf(args, "--nome");
                string nomeRef = iNome >= 0 && iNome + 1 < args.Length ? args[iNome + 1] : Environment.UserName;
                Comparacao.Exportar(args[iRef + 1], nomeRef);
                Console.WriteLine($"Referência ({nomeRef}) gravada em {args[iRef + 1]}");
                return 0;
            }
            Console.Title = "OtimizaPC — Diagnóstico";
            Console.WriteLine($"OtimizaPC {Versao} — diagnóstico do PC para jogos");
            Console.WriteLine("Só lê informações. Nada é alterado no seu computador.\n");

            bool semAbrir = args.Contains("--sem-abrir");
            int iSaida = Array.IndexOf(args, "--saida");
            string pasta = iSaida >= 0 && iSaida + 1 < args.Length ? args[iSaida + 1]
                         : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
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
                ("áudio e microfone (teste de 6 s)", Checks.Microfone),
                ("comparação com o PC de referência", Comparacao.Comparar),
            };

            foreach (var (nome, fn) in etapas)
            {
                Console.Write($"  Lendo {nome}... ");
                var sw = Stopwatch.StartNew();
                try
                {
                    fn(c);
                    Console.WriteLine($"ok ({sw.ElapsedMilliseconds} ms)");
                }
                catch (Exception ex)
                {
                    c.Add(nome, Nivel.Info, Impacto.Nenhum, $"Não consegui ler: {nome}", ex.GetType().Name + ": " + ex.Message);
                    Console.WriteLine("falhou — " + ex.Message);
                }
            }

            string arq = Path.Combine(pasta, $"Diagnostico_PC_{Limpo(Environment.MachineName)}_{DateTime.Now:yyyy-MM-dd_HH-mm}.html");
            File.WriteAllText(arq, Relatorio.Gerar(c), new UTF8Encoding(true));

            int p = c.Achados.Count(a => a.Nivel == Nivel.Problema), at = c.Achados.Count(a => a.Nivel == Nivel.Atencao);
            Console.WriteLine($"\n{p} problema(s) e {at} ponto(s) de atenção.");
            Console.WriteLine("Relatório salvo em:\n  " + arq);

            if (!semAbrir)
            {
                try { Process.Start(arq); } catch { }
                Console.WriteLine("\nO relatório abriu no navegador. Mande esse arquivo pra quem vai te ajudar.");
                Console.WriteLine("Aperte Enter para fechar.");
                Console.ReadLine();
            }
            return 0;
        }

        static string Limpo(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray());
    }
}
