using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace OtimizaPC
{
    /// <summary>
    /// Atualização automática: vê a última versão publicada no GitHub, baixa, confere o SHA-256 que o GitHub
    /// informa e troca o próprio .exe (o Windows deixa renomear um .exe aberto, só não deixa apagar).
    /// Qualquer falha deixa o .exe atual como estava.
    /// </summary>
    static class Atualizador
    {
        const string Repo = "diejoe167/FPS-De-Elite";
        const string UrlApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public const string UrlBaixar = "https://github.com/" + Repo + "/releases/latest";

        public enum Resultado { EmDia, Trocado, SemPermissao, Falhou }

        /// <summary>Guardado no início: depois da troca o processo atual passa a ser o ".antigo".</summary>
        static readonly string Exe = Process.GetCurrentProcess().MainModule.FileName;

        /// <summary>Apaga o .exe antigo que sobrou da última troca (se já puder).</summary>
        public static void LimparAntigo()
        {
            foreach (var f in new[] { Exe + ".antigo", Exe + ".novo" })
                try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        public static Resultado Atualizar(out string versao, out string detalhe)
        {
            versao = null; detalhe = null;
            using (var trava = new Mutex(false, "FPSDeElite_Atualizador"))
            {
                bool minha;
                try { minha = trava.WaitOne(0); } catch (AbandonedMutexException) { minha = true; }
                if (!minha) return Resultado.EmDia; // outra janela já está cuidando disso
                try { return Trocar(out versao, out detalhe); }
                catch (Exception ex) { detalhe = ex.Message; return Resultado.Falhou; }
                finally { trava.ReleaseMutex(); }
            }
        }

        static Resultado Trocar(out string versao, out string detalhe)
        {
            versao = null; detalhe = null;
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(Baixar(UrlApi, 8000)));
            string v = ((string)d["tag_name"]).TrimStart('v', 'V');
            if (!Version.TryParse(v, out var nova) || nova <= new Version(Program.Versao)) return Resultado.EmDia;
            versao = v;

            var arq = ((ArrayList)d["assets"]).Cast<Dictionary<string, object>>()
                .FirstOrDefault(a => ((string)a["name"]).EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            string url = arq?["browser_download_url"] as string ?? "";
            string hash = arq != null && arq.TryGetValue("digest", out var dg) ? dg as string ?? "" : "";
            if (!url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase) || !hash.StartsWith("sha256:"))
                throw new Exception("a versão publicada não tem o arquivo ou o código de conferência");

            string exe = Exe, novo = exe + ".novo", antigo = exe + ".antigo";
            try { File.WriteAllBytes(novo, new byte[0]); }
            catch { detalhe = "sem permissão para gravar na pasta do programa"; return Resultado.SemPermissao; }

            try
            {
                var bytes = Baixar(url, 60000);
                string meu;
                using (var sha = SHA256.Create()) meu = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                if (!meu.Equals(hash.Substring(7), StringComparison.OrdinalIgnoreCase)) throw new Exception("o arquivo baixado não confere (SHA-256 diferente)");
                File.WriteAllBytes(novo, bytes);
                // Se publicarem o .exe errado na release, trocar faria o app se "atualizar" para sempre.
                string dentro = (FileVersionInfo.GetVersionInfo(novo).ProductVersion ?? "").Split('+')[0];
                if (dentro != v) throw new Exception($"o arquivo publicado é da versão {dentro}, não {v}");

                if (File.Exists(antigo)) File.Delete(antigo);
                File.Move(exe, antigo);
                try { File.Move(novo, exe); }
                catch { File.Move(antigo, exe); throw; }
                return Resultado.Trocado;
            }
            finally { try { if (File.Exists(novo)) File.Delete(novo); } catch { } }
        }

        static byte[] Baixar(string url, int limite)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "FPS-De-Elite";
            r.Timeout = r.ReadWriteTimeout = limite;
            using (var resp = r.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        /// <summary>Abre o .exe já trocado.</summary>
        public static void Reabrir() => Process.Start(new ProcessStartInfo(Exe, "--atualizado") { UseShellExecute = false });
    }
}
