using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace OtimizaPC
{
    /// <summary>
    /// Um ajuste que o OtimizaPC sabe aplicar sozinho. Cada um sabe ler como está, guardar o estado
    /// antigo (Salvar), aplicar e voltar ao que era (Restaurar).
    /// </summary>
    class Ajuste
    {
        public string Id, Grupo, Titulo, Explica, Alvo;
        public string Atual, Resultado;
        public bool Precisa, Marcado, Admin, Reiniciar, SemDesfazer;
        public Func<string> LerAtual;
        public Func<string> Salvar;
        public Action Aplicar;
        public Action<string> Restaurar;
        /// <summary>Confere se ficou como deveria. Padrão: o estado lido é igual ao alvo.</summary>
        public Func<bool> Ok;
        /// <summary>Mensagem que o próprio ajuste deixa ao aplicar (ex.: quanto espaço liberou).</summary>
        public string Nota;

        public bool Conferir() => Ok != null ? Ok() : string.Equals(LerAtual(), Alvo, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Um valor do registro que um ajuste muda. Novo é calculado na hora de aplicar.</summary>
    class ValorReg
    {
        public RegistryHive H;
        public string Caminho, Nome;
        public RegistryView View = RegistryView.Registry64;
        public Func<string> Novo;
    }

    static class Ajustes
    {
        const RegistryHive HKLM = RegistryHive.LocalMachine, HKCU = RegistryHive.CurrentUser;

        public static bool EhAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        // =====================================================================================
        // Catálogo
        // =====================================================================================

        /// <summary>
        /// Monta todos os ajustes que dá para montar neste PC (inclusive os que já estão certos,
        /// porque o "Desfazer" precisa deles). Precisa = vale a pena aplicar agora.
        /// </summary>
        public static List<Ajuste> Montar(Contexto c, string micCaptou)
        {
            var l = new List<Ajuste>();
            void Tenta(string oque, Action a)
            {
                try { a(); }
                catch (Exception ex) { Debug.WriteLine(oque + ": " + ex.Message); }
            }

            Tenta("energia", () => Energia(l, c));
            Tenta("windows", () => WindowsJogos(l, c));
            Tenta("efeitos", () => Efeitos(l));
            Tenta("paginação", () => Paginacao(l, c));
            Tenta("monitores", () => Monitores(l));
            Tenta("mouse", () => Mouse(l));
            Tenta("jogos", () => Jogos(l, c));
            Tenta("cache", () => Cache(l, c));
            Tenta("microfone", () => Microfone(l, micCaptou));
            Tenta("inicialização", () => Inicializacao(l));

            foreach (var a in l)
            {
                try { a.Atual = a.LerAtual(); } catch { a.Atual = "?"; }
            }
            return l;
        }

        static Ajuste Novo(List<Ajuste> l, string id, string grupo, string titulo, string explica)
        {
            var a = new Ajuste { Id = id, Grupo = grupo, Titulo = titulo, Explica = explica };
            l.Add(a);
            return a;
        }

        /// <summary>Ajuste feito só de valores do registro (guarda e volta cada valor).</summary>
        static Ajuste PorRegistro(List<Ajuste> l, string id, string grupo, string titulo, string explica, string alvo, Func<string> ler,
            ValorReg[] vals, Action depois = null)
        {
            var a = Novo(l, id, grupo, titulo, explica);
            a.Alvo = alvo;
            a.LerAtual = ler;
            a.Admin = vals.Any(v => v.H == HKLM);
            a.Salvar = () => string.Join(";", vals.Select(v => RegRaw.Ler(v.H, v.Caminho, v.Nome, v.View)));
            a.Aplicar = () =>
            {
                foreach (var v in vals) RegRaw.Gravar(v.H, v.Caminho, v.Nome, v.Novo(), v.View);
                depois?.Invoke();
            };
            a.Restaurar = s =>
            {
                var p = s.Split(';');
                for (int i = 0; i < vals.Length && i < p.Length; i++) RegRaw.Gravar(vals[i].H, vals[i].Caminho, vals[i].Nome, p[i], vals[i].View);
                depois?.Invoke();
            };
            return a;
        }

        static ValorReg V(RegistryHive h, string caminho, string nome, string novo) => new ValorReg { H = h, Caminho = caminho, Nome = nome, Novo = () => novo };
        static ValorReg V(RegistryHive h, string caminho, string nome, Func<string> novo) => new ValorReg { H = h, Caminho = caminho, Nome = nome, Novo = novo };

        // ---------------------------------------------------------------- Energia
        const string AltoDesempenho = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        const string DesempenhoMaximo = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        const string SubCpu = "54533251-82be-4824-96c1-47b60b740d00";

        static string NomePlano(Guid g)
        {
            switch (g.ToString().ToLowerInvariant())
            {
                case "381b4222-f694-41f0-9685-ff5bb260df2e": return "Equilibrado";
                case AltoDesempenho: return "Alto desempenho";
                case "a1841308-3541-4fab-bc81-f71556f20b4a": return "Economia de energia";
                case DesempenhoMaximo: return "Desempenho máximo";
            }
            return NativeAj.NomeDoPlano(g) ?? "personalizado";
        }

        static void Energia(List<Ajuste> l, Contexto c)
        {
            const string g = "Energia";
            var ativo = Native.PlanoAtivo();
            if (ativo == null) return;

            var p = Novo(l, "plano", g, "Plano de energia \"Alto desempenho\"",
                "O plano Equilibrado baixa a velocidade do processador entre um quadro e outro, o que dá engasgos. O Alto desempenho deixa a CPU pronta o tempo todo." +
                (c.Notebook ? " Em notebook gasta mais bateria: use na tomada." : ""));
            p.Admin = true;
            p.Alvo = "Alto desempenho";
            p.LerAtual = () => { var x = Native.PlanoAtivo(); return x == null ? "?" : NomePlano(x.Value); };
            string idAtivo = ativo.Value.ToString().ToLowerInvariant();
            p.Precisa = idAtivo == "381b4222-f694-41f0-9685-ff5bb260df2e" || idAtivo == "a1841308-3541-4fab-bc81-f71556f20b4a";
            p.Marcado = !c.Notebook;
            p.Ok = () => { var x = Native.PlanoAtivo(); return x != null && (x.Value == new Guid(AltoDesempenho) || x.Value == new Guid(DesempenhoMaximo) || NomePlano(x.Value) == "Alto desempenho"); };
            p.Salvar = () => Native.PlanoAtivo()?.ToString() ?? "";
            p.Aplicar = () =>
            {
                var alto = new Guid(AltoDesempenho);
                if (NativeAj.PowerSetActiveScheme(IntPtr.Zero, ref alto) == 0) return;
                // Em alguns PCs o plano vem escondido/apagado: cria uma cópia dele a partir do modelo do Windows
                var (cod, saida) = Executar("powercfg.exe", "-duplicatescheme " + AltoDesempenho);
                var m = Regex.Match(saida, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                if (cod != 0 || !m.Success) throw new Exception("o Windows não deixou criar o plano Alto desempenho");
                var novo = new Guid(m.Value);
                Checar(NativeAj.PowerSetActiveScheme(IntPtr.Zero, ref novo));
            };
            p.Restaurar = s => { var x = new Guid(s); Checar(NativeAj.PowerSetActiveScheme(IntPtr.Zero, ref x)); };

            void Config(string id, string titulo, string explica, string sub, string set, uint alvo, Func<uint, string> texto, Func<uint, bool> precisa, bool marcado)
            {
                if (Native.Energia(ativo.Value, sub, set) == null) return;
                var a = Novo(l, id, g, titulo, explica);
                a.Admin = true;
                a.Alvo = texto(alvo);
                a.LerAtual = () => { var x = Native.PlanoAtivo(); var v = x == null ? null : Native.Energia(x.Value, sub, set); return v == null ? "?" : texto(v.Value); };
                var atual = Native.Energia(ativo.Value, sub, set).Value;
                a.Precisa = precisa(atual);
                a.Marcado = marcado;
                a.Salvar = () => { var x = Native.PlanoAtivo().Value; return x + "|" + Native.Energia(x, sub, set); };
                a.Aplicar = () => EscreverEnergia(Native.PlanoAtivo().Value, sub, set, alvo);
                a.Restaurar = s =>
                {
                    var pp = s.Split('|');
                    if (pp.Length == 2 && uint.TryParse(pp[1], out uint v)) EscreverEnergia(new Guid(pp[0]), sub, set, v);
                };
            }

            Config("cpu_min", "Estado mínimo do processador: 100%",
                "Com o mínimo baixo (5%), o processador fica \"dormindo\" e demora para acelerar quando o jogo pede. Em 100% ele já está pronto.",
                SubCpu, "893dee8e-2bef-41e0-89c6-b55d0929964c", 100, v => $"{v}%", v => v < 100, !c.Notebook);
            Config("pcie", "Economia de energia do PCIe: desligada",
                "A economia do PCIe deixa a placa de vídeo entrar em modo de economia entre um uso e outro; em jogo isso pode dar microtravadas.",
                "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, v => v == 0 ? "desligada" : v == 1 ? "moderada" : "máxima", v => v != 0, !c.Notebook);
            Config("usb", "Suspensão seletiva de USB: desligada",
                "Só vale se o mouse, teclado ou headset USB dá travadinhas ou desconecta sozinho. Se não dá problema, pode deixar como está.",
                "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, v => v == 0 ? "desligada" : "ligada", v => v != 0, false);
        }

        static void EscreverEnergia(Guid plano, string sub, string set, uint valor)
        {
            Guid s = new Guid(sub), k = new Guid(set);
            Checar(NativeAj.PowerWriteACValueIndex(IntPtr.Zero, ref plano, ref s, ref k, valor));
            var ativo = Native.PlanoAtivo();
            if (ativo == plano) Checar(NativeAj.PowerSetActiveScheme(IntPtr.Zero, ref plano)); // reaplica para valer na hora
        }

        static void Checar(uint r)
        {
            if (r != 0) throw new Exception($"o Windows recusou (código {r})");
        }

        // ---------------------------------------------------------------- Windows e jogos
        static void WindowsJogos(List<Ajuste> l, Contexto c)
        {
            const string g = "Windows e jogos";
            const string gamebar = @"Software\Microsoft\GameBar", dvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

            var a = PorRegistro(l, "modo_jogo", g, "Ligar o Modo de Jogo",
                "O Modo de Jogo dá prioridade ao jogo e segura atualizações do Windows enquanto você joga.",
                "ligado", () => Reg.Int(HKCU, gamebar, "AutoGameModeEnabled") == 0 ? "desligado" : "ligado",
                new[] { V(HKCU, gamebar, "AutoGameModeEnabled", RegRaw.D(1)), V(HKCU, gamebar, "AllowAutoGameMode", RegRaw.D(1)) });
            a.Precisa = a.LerAtual() != a.Alvo; a.Marcado = true;

            a = PorRegistro(l, "gravacao", g, "Desligar a gravação em segundo plano do Xbox",
                "O Windows fica gravando os últimos minutos do jogo o tempo todo, e isso custa FPS. Não mexe nos clipes da NVIDIA (ShadowPlay/App NVIDIA), do Discord ou do Medal.",
                "desligada", () => Reg.Int(HKCU, dvr, "HistoricalCaptureEnabled") == 1 ? "ligada" : "desligada",
                new[] { V(HKCU, dvr, "HistoricalCaptureEnabled", RegRaw.D(0)) });
            a.Precisa = a.LerAtual() != a.Alvo; a.Marcado = true;

            a = PorRegistro(l, "gamedvr", g, "Desligar a captura de jogo do Xbox (Win + G / Win + Alt + PrtSc)",
                "Desliga a captura de tela e de vídeo pelo Xbox Game Bar. Não marque se você tira print ou grava clipe pelo Win + G. Os clipes da NVIDIA continuam funcionando.",
                "desligada", () => Reg.Int(HKCU, @"System\GameConfigStore", "GameDVR_Enabled") == 0 ? "desligada" : "ligada",
                new[] { V(HKCU, @"System\GameConfigStore", "GameDVR_Enabled", RegRaw.D(0)), V(HKCU, dvr, "AppCaptureEnabled", RegRaw.D(0)) });
            a.Precisa = a.LerAtual() != a.Alvo; a.Marcado = false;

            const string prio = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
            a = PorRegistro(l, "agendamento", g, "Agendamento do processador: \"Programas\" (38, como no PC modelo)",
                "Dá fatias de tempo do processador maiores para o programa que está na frente (o jogo) do que para os que rodam por trás.",
                "Programas (38)", () =>
                {
                    int? sep = Reg.Int(HKLM, prio, "Win32PrioritySeparation");
                    return sep == null ? "padrão" : $"{((sep.Value & 3) == 0 ? "Serviços em segundo plano" : "Programas")} ({sep})";
                },
                new[] { V(HKLM, prio, "Win32PrioritySeparation", RegRaw.D(38)) });
            a.Precisa = a.LerAtual() != a.Alvo; a.Marcado = true;

            if (Win.Build >= 22000)
            {
                const string dx = @"Software\Microsoft\DirectX\UserGpuPreferences";
                a = PorRegistro(l, "janela", g, "Ligar as otimizações para jogos em janela (Windows 11)",
                    "Faz jogos em janela/sem bordas funcionarem com o mesmo atraso baixo da tela cheia.",
                    "ligadas", () => (Reg.Str(HKCU, dx, "DirectXUserGlobalSettings") ?? "").Contains("SwapEffectUpgradeEnable=1") ? "ligadas" : "desligadas",
                    new[] { V(HKCU, dx, "DirectXUserGlobalSettings", () => RegRaw.S(TrocarPar(Reg.Str(HKCU, dx, "DirectXUserGlobalSettings"), "SwapEffectUpgradeEnable", "1"))) });
                a.Precisa = a.LerAtual() != a.Alvo; a.Marcado = true;
            }
        }

        /// <summary>Troca (ou acrescenta) um par "Chave=valor;" numa string do tipo "A=1;B=2;".</summary>
        static string TrocarPar(string s, string chave, string valor)
        {
            var pares = (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(x => !x.StartsWith(chave + "=", StringComparison.OrdinalIgnoreCase)).ToList();
            pares.Add(chave + "=" + valor);
            return string.Join(";", pares) + ";";
        }

        // ---------------------------------------------------------------- Efeitos visuais (como os do PC modelo)
        const string Desk = @"Control Panel\Desktop", Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        static void Efeitos(List<Ajuste> l)
        {
            // Alvo = as configurações do PC modelo (as mesmas chaves que a comparação lê)
            var alvo = new Dictionary<string, string>
            {
                ["fx_minmax"] = "desligado", ["fx_barra"] = "desligado", ["fx_menus"] = "desligado", ["fx_combo"] = "desligado",
                ["fx_rolagem"] = "desligado", ["fx_esmaecer"] = "ligado", ["fx_itens"] = "desligado", ["fx_dicas"] = "desligado",
                ["fx_ponteiro"] = "desligado", ["fx_sombra_jan"] = "desligado", ["fx_icones"] = "desligado", ["fx_selecao"] = "desligado",
                ["fx_peek"] = "desligado", ["fx_arrastar"] = "ligado", ["fx_fontes"] = "ligado",
            };
            Func<string> ler = () =>
            {
                int dif = Comparacao.Ler().Count(i => alvo.TryGetValue(i.Chave, out var v) && i.Valor != v);
                return dif == 0 ? "como no PC modelo" : $"{dif} efeito(s) diferente(s)";
            };
            Func<string> mascara = () =>
            {
                var m = (Reg.Get(HKCU, Desk, "UserPreferencesMask") as byte[] ?? new byte[] { 0x9E, 0x1E, 0x07, 0x80, 0x12, 0x00, 0x00, 0x00 }).ToArray();
                if (m.Length < 8) Array.Resize(ref m, 8);
                m[0] = (byte)(m[0] & ~(0x02 | 0x04 | 0x08));
                m[1] = (byte)((m[1] | 0x02) & ~(0x04 | 0x08 | 0x20));
                m[2] = (byte)(m[2] & ~0x04);
                return RegRaw.B(m);
            };
            var a = PorRegistro(l, "efeitos", "Windows e jogos", "Efeitos visuais como os do PC modelo (sem animações e sombras)",
                "Desliga animações de janelas, sombras e esmaecimentos, deixando só a suavização das fontes e o conteúdo da janela ao arrastar. Ganho pequeno, mas o Windows fica mais \"seco\" e rápido. Algumas mudanças só aparecem depois de reiniciar.",
                "como no PC modelo", ler,
                new[]
                {
                    V(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", RegRaw.D(3)),
                    V(HKCU, Desk + @"\WindowMetrics", "MinAnimate", RegRaw.S("0")),
                    V(HKCU, Adv, "TaskbarAnimations", RegRaw.D(0)),
                    V(HKCU, Adv, "ListviewShadow", RegRaw.D(0)),
                    V(HKCU, Adv, "ListviewAlphaSelect", RegRaw.D(0)),
                    V(HKCU, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", RegRaw.D(0)),
                    V(HKCU, Desk, "DragFullWindows", RegRaw.S("1")),
                    V(HKCU, Desk, "FontSmoothing", RegRaw.S("2")),
                    V(HKCU, Desk, "UserPreferencesMask", mascara),
                }, EfeitosAoVivo);
            a.Precisa = a.LerAtual() != a.Alvo;
            a.Marcado = false;
        }

        /// <summary>Avisa o Windows dos efeitos gravados no registro, para valer sem precisar sair e entrar.</summary>
        static void EfeitosAoVivo()
        {
            var m = Reg.Get(HKCU, Desk, "UserPreferencesMask") as byte[] ?? new byte[8];
            bool B(int i, int bit) => m.Length > i && (m[i] & bit) != 0;
            const uint F = 0x3; // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
            void Liga(uint spi, bool v) => NativeAj.SystemParametersInfo(spi, 0, (IntPtr)(v ? 1 : 0), F);
            Liga(0x1003, B(0, 0x02)); // menus
            Liga(0x1005, B(0, 0x04)); // caixas de combinação
            Liga(0x1007, B(0, 0x08)); // rolagem suave
            Liga(0x1013, B(1, 0x02)); // esmaecer menus
            Liga(0x1015, B(1, 0x04)); // esmaecer itens
            Liga(0x1017, B(1, 0x08)); // dicas
            Liga(0x101B, B(1, 0x20)); // sombra do ponteiro
            Liga(0x1025, B(2, 0x04)); // sombra das janelas
            NativeAj.SystemParametersInfo(0x0025, Reg.Str(HKCU, Desk, "DragFullWindows") == "0" ? 0u : 1u, IntPtr.Zero, F);
            NativeAj.SystemParametersInfo(0x004B, Reg.Str(HKCU, Desk, "FontSmoothing") == "0" ? 0u : 1u, IntPtr.Zero, F);
            var ai = new NativeAj.ANIMATIONINFO { cbSize = 8, iMinAnimate = Reg.Str(HKCU, Desk + @"\WindowMetrics", "MinAnimate") == "0" ? 0 : 1 };
            NativeAj.SystemParametersInfo(0x0049, 8, ref ai, F);
        }

        // ---------------------------------------------------------------- Arquivo de paginação
        static void Paginacao(List<Ajuste> l, Contexto c)
        {
            const string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            string disco = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
            Func<string[]> linhas = () => Reg.Get(HKLM, mm, "PagingFiles") as string[] ?? new string[0];
            Func<string> ler = () =>
            {
                var ls = linhas().Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
                if (ls.Length == 0) return "desligado";
                if (ls.Any(x => x.StartsWith("?"))) return "automático";
                int soma = 0;
                foreach (var x in ls)
                {
                    var p = x.Split(' ');
                    if (p.Length < 3 || !int.TryParse(p[1], out int ini) || ini == 0) return "automático";
                    soma += ini;
                }
                return $"fixo {soma} MB";
            };
            var a = PorRegistro(l, "paginacao", "Memória", $"Arquivo de paginação fixo em 16 GB no {disco}",
                "Com pouca RAM, o jogo usa a paginação como \"reserva\" quando a memória da placa de vídeo enche. Em automático o Windows fica aumentando e diminuindo esse arquivo no meio do jogo (travadas) e pode não ter espaço suficiente. Fixo em 16 GB foi o que resolveu as quedas de FPS no PC modelo. Ocupa 16 GB do disco. Vale depois de reiniciar.",
                "fixo 16384 MB", ler,
                new[] { new ValorReg { H = HKLM, Caminho = mm, Nome = "PagingFiles", Novo = () => RegRaw.M($"{disco.ToLowerInvariant()}\\pagefile.sys 16384 16384") } });
            a.Reiniciar = true;
            a.Marcado = false;
            var atuais = linhas().Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            bool soNoSistema = atuais.All(x => x.StartsWith("?") || x.StartsWith(disco, StringComparison.OrdinalIgnoreCase));
            string atual = ler();
            int fixo = atual.StartsWith("fixo ") ? int.Parse(Regex.Match(atual, @"\d+").Value) : 0;
            a.Precisa = c.RamGB > 0 && c.RamGB <= 16.5 && soNoSistema && fixo < 16384 && (c.LivreC < 0 || c.LivreC >= 20);
        }

        // ---------------------------------------------------------------- Monitores
        static void Monitores(List<Ajuste> l)
        {
            var dd = Native.NovoDD();
            int n = 0;
            for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++, dd = Native.NovoDD())
            {
                if ((dd.StateFlags & 0x1) == 0) continue;
                var cur = Native.NovoDM();
                if (!Native.EnumDisplaySettings(dd.DeviceName, -1, ref cur)) continue;
                n++;
                string dev = dd.DeviceName;
                int max = MaxHz(dev, cur.dmPelsWidth, cur.dmPelsHeight);
                bool principal = (dd.StateFlags & 0x4) != 0;
                var a = Novo(l, "hz:" + dev, "Monitor", $"Monitor {n}{(principal ? " (principal)" : "")}: usar {max} Hz",
                    $"O Windows deixou o monitor numa taxa menor do que ele aguenta. Com {max} Hz você enxerga mais quadros por segundo e o jogo fica mais fluido. Se a tela piscar ou ficar preta, espere 15 segundos (o Windows volta sozinho) e use o Desfazer.");
                a.Alvo = $"{max} Hz";
                a.LerAtual = () => { var m = Native.NovoDM(); return Native.EnumDisplaySettings(dev, -1, ref m) ? $"{m.dmDisplayFrequency} Hz" : "?"; };
                a.Precisa = max > cur.dmDisplayFrequency + 1;
                a.Marcado = true;
                a.Salvar = () => { var m = Native.NovoDM(); Native.EnumDisplaySettings(dev, -1, ref m); return m.dmDisplayFrequency.ToString(); };
                a.Aplicar = () => MudarHz(dev, MaxHz(dev, 0, 0));
                a.Restaurar = s => MudarHz(dev, int.Parse(s));
            }
        }

        /// <summary>Maior Hz na resolução atual (ou na informada).</summary>
        static int MaxHz(string dev, int w, int h)
        {
            var cur = Native.NovoDM();
            Native.EnumDisplaySettings(dev, -1, ref cur);
            if (w == 0) { w = cur.dmPelsWidth; h = cur.dmPelsHeight; }
            int max = 0;
            var m = Native.NovoDM();
            for (int j = 0; Native.EnumDisplaySettings(dev, j, ref m); j++, m = Native.NovoDM())
                if (m.dmPelsWidth == w && m.dmPelsHeight == h && m.dmDisplayFrequency > max) max = m.dmDisplayFrequency;
            return max;
        }

        static void MudarHz(string dev, int hz)
        {
            var m = Native.NovoDM();
            if (!Native.EnumDisplaySettings(dev, -1, ref m)) throw new Exception("não consegui ler o monitor");
            if (m.dmDisplayFrequency == hz) return;
            m.dmDisplayFrequency = hz;
            m.dmFields = 0x400000; // DM_DISPLAYFREQUENCY
            int r = NativeAj.ChangeDisplaySettingsEx(dev, ref m, IntPtr.Zero, 0x1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
            if (r != 0) throw new Exception($"o Windows não aceitou {hz} Hz (código {r})");
        }

        // ---------------------------------------------------------------- Mouse
        static void Mouse(List<Ajuste> l)
        {
            const string k = @"Control Panel\Mouse";
            var a = PorRegistro(l, "mouse", "Mouse", "Desligar a aceleração do mouse (\"Aumentar a precisão do ponteiro\")",
                "Com a aceleração, a mira anda mais ou menos dependendo da velocidade do movimento: fica impossível criar memória muscular. Desligada, o mesmo movimento da mão sempre dá o mesmo movimento na tela. No começo o mouse pode parecer mais lento no Windows.",
                "desligada", () => Reg.Str(HKCU, k, "MouseSpeed") == "0" ? "desligada" : "ligada",
                new[] { V(HKCU, k, "MouseSpeed", RegRaw.S("0")), V(HKCU, k, "MouseThreshold1", RegRaw.S("0")), V(HKCU, k, "MouseThreshold2", RegRaw.S("0")) },
                () =>
                {
                    int Ler(string n) => int.TryParse(Reg.Str(HKCU, k, n), out int v) ? v : 0;
                    var p = new[] { Ler("MouseThreshold1"), Ler("MouseThreshold2"), Ler("MouseSpeed") };
                    NativeAj.SystemParametersInfo(0x0004 /* SPI_SETMOUSE */, 0, p, 0x3);
                });
            a.Precisa = a.LerAtual() != a.Alvo;
            a.Marcado = true;
        }

        // ---------------------------------------------------------------- Jogos (placa por jogo, Overwatch)
        static void Jogos(List<Ajuste> l, Contexto c)
        {
            const string g = "Overwatch e jogos";
            const string gpuPref = @"Software\Microsoft\DirectX\UserGpuPreferences";
            const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

            string owExe = AcharOverwatch(c);
            string NomeJogo(string exe)
            {
                foreach (var j in c.PastasJogos)
                    if (exe.StartsWith(j.Value.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return j.Key;
                return Path.GetFileNameWithoutExtension(exe);
            }
            bool EmJogo(string exe) => c.PastasJogos.Any(j => exe.StartsWith(j.Value.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

            // Placa por jogo: todos os .exe já cadastrados nas Configurações de gráficos + o Overwatch
            var exes = new List<string>();
            using (var k = Reg.Open(HKCU, gpuPref))
                if (k != null) exes.AddRange(k.GetValueNames().Where(n => !n.Equals("DirectXUserGlobalSettings", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
            if (owExe != null && !exes.Any(e => e.Equals(owExe, StringComparison.OrdinalIgnoreCase))) exes.Add(owExe);
            foreach (var exe in exes)
            {
                string e = exe;
                Func<string> ler = () =>
                {
                    var m = Regex.Match(Reg.Str(HKCU, gpuPref, e) ?? "", @"GpuPreference=(\d)");
                    return !m.Success ? "sem escolha" : m.Groups[1].Value == "2" ? "Alto desempenho" : m.Groups[1].Value == "1" ? "Economia de energia" : "Windows decide";
                };
                var a = PorRegistro(l, "gpu:" + e.ToLowerInvariant(), g, $"{NomeJogo(e)}: rodar na placa de vídeo dedicada (\"Alto desempenho\")",
                    $"Este PC tem duas placas de vídeo (a integrada do processador e a {c.GpuNome}). Marcar \"Alto desempenho\" garante que o jogo abra na placa forte. ({e})",
                    "Alto desempenho", ler,
                    new[] { V(HKCU, gpuPref, e, () => RegRaw.S(TrocarPar(Reg.Str(HKCU, gpuPref, e), "GpuPreference", "2"))) });
                a.Precisa = c.DuasGpus && (EmJogo(e) || e == owExe) && File.Exists(e) && a.LerAtual() != a.Alvo;
                a.Marcado = true;
            }

            string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Overwatch", "Settings", "Settings_v0.ini");
            string IniVal(string chave)
            {
                if (!File.Exists(ini)) return null;
                foreach (var linha in File.ReadAllLines(ini))
                {
                    var m = Regex.Match(linha, "^\\s*" + chave + "\\s*=\\s*\"?([^\"]*)\"?\\s*$");
                    if (m.Success) return m.Groups[1].Value;
                }
                return null;
            }

            if (owExe != null)
            {
                const string flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
                var a = PorRegistro(l, "ow_fso", g, "Overwatch: marcar \"Desabilitar otimizações de tela cheia\"",
                    "Com o jogo em TELA CHEIA, essa opção faz o Overwatch usar a tela cheia de verdade, com menos atraso. É a mesma opção que fica em Propriedades → Compatibilidade do Overwatch.exe. (" + owExe + ")",
                    "marcada", () => (Reg.Str(HKCU, layers, owExe) ?? "").Contains(flag) ? "marcada" : "desmarcada",
                    new[]
                    {
                        V(HKCU, layers, owExe, () =>
                        {
                            string s = (Reg.Str(HKCU, layers, owExe) ?? "").Trim();
                            if (s.Contains(flag)) return RegRaw.S(s);
                            return RegRaw.S(s.Length == 0 ? "~ " + flag : s + " " + flag);
                        })
                    });
                a.Precisa = IniVal("WindowMode") == "2" && a.LerAtual() != a.Alvo;
                a.Marcado = true;
            }

            if (File.Exists(ini))
            {
                string[] q = { "Baixa", "Média", "Alta", "Ultra", "Épica" };
                var a = Novo(l, "ow_textura", g, "Overwatch: detalhe da textura em Alta",
                    $"Textura em Ultra/Épica enche a memória da placa de vídeo ({c.VramGB:0} GB); quando estoura, o FPS despenca de repente. Em Alta a diferença visual é mínima. O Overwatch precisa estar FECHADO.");
                a.Alvo = "Alta";
                a.LerAtual = () => int.TryParse(IniVal("TextureDetail"), out int t) && t >= 0 && t < q.Length ? q[t] : "?";
                int.TryParse(IniVal("TextureDetail"), out int tex);
                a.Precisa = tex >= 3 && c.VramGB > 0 && c.VramGB <= 8.5;
                a.Marcado = true;
                a.Salvar = () => IniVal("TextureDetail") ?? "";
                a.Aplicar = () => GravarIni(ini, "TextureDetail", "2");
                a.Restaurar = s => { if (s.Length > 0) GravarIni(ini, "TextureDetail", s); };
            }
        }

        static string AcharOverwatch(Contexto c)
        {
            var cand = new List<string>();
            foreach (var chave in new[] { @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", @"Software\Microsoft\DirectX\UserGpuPreferences" })
                using (var k = Reg.Open(HKCU, chave))
                    if (k != null) cand.AddRange(k.GetValueNames().Where(n => n.EndsWith(@"\Overwatch.exe", StringComparison.OrdinalIgnoreCase)));
            foreach (var j in c.PastasJogos.Where(j => j.Key.IndexOf("Overwatch", StringComparison.OrdinalIgnoreCase) >= 0))
                cand.Add(Path.Combine(j.Value, "_retail_", "Overwatch.exe"));
            cand.Add(@"C:\Program Files (x86)\Overwatch\_retail_\Overwatch.exe");
            cand.Add(@"C:\Program Files\Overwatch\_retail_\Overwatch.exe");
            return cand.FirstOrDefault(File.Exists);
        }

        static void GravarIni(string ini, string chave, string valor)
        {
            if (Regex.IsMatch(File.ReadAllText(ini), "^\\s*" + chave + "\\s*=\\s*\"?" + Regex.Escape(valor) + "\"?\\s*$", RegexOptions.Multiline)) return; // já está assim
            if (Process.GetProcessesByName("Overwatch").Length > 0) throw new Exception("feche o Overwatch e tente de novo (o jogo regrava o arquivo ao fechar)");
            var bytes = File.ReadAllBytes(ini);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string txt = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            var rx = new Regex("^(\\s*" + chave + "\\s*=\\s*\"?)[^\"\\r\\n]*(\"?)", RegexOptions.Multiline);
            if (!rx.IsMatch(txt)) throw new Exception("não achei a opção no arquivo de configurações do jogo");
            txt = rx.Replace(txt, m => m.Groups[1].Value + valor + m.Groups[2].Value, 1);
            File.WriteAllText(ini, txt, new UTF8Encoding(bom));
        }

        // ---------------------------------------------------------------- Cache de shaders
        static void Cache(List<Ajuste> l, Contexto c)
        {
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var pastas = new[] { @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"NVIDIA Corporation\NV_Cache", @"AMD\DxCache", @"AMD\DxcCache", @"AMD\VkCache" }
                .Select(p => Path.Combine(la, p)).Where(Directory.Exists).ToList();
            if (pastas.Count == 0) return;
            Func<double> total = () => pastas.Sum(p => Tamanho(p)) / (1024.0 * 1024 * 1024);
            double gb = total();
            var a = Novo(l, "cache", "Limpeza", $"Apagar o cache de shaders da placa de vídeo ({Fmt.GB(gb)})",
                "É o \"pré-cozido\" dos efeitos dos jogos. Ele cresce sem parar e ocupa o disco à toa. Apagar é seguro: a 1ª partida de cada jogo depois pode engasgar um pouco enquanto o cache é refeito. Feche os jogos antes. Não tem desfazer (nem precisa: o cache se refaz sozinho). Depois, no Painel da NVIDIA → Gerenciar configurações 3D → Tamanho do cache de shader → 10 GB, para não encher de novo.");
            a.SemDesfazer = true;
            a.Alvo = "vazio";
            a.LerAtual = () => { double t = total(); return t < 0.3 ? "vazio" : Fmt.GB(t); };
            a.Ok = () => true;
            a.Precisa = gb > 10;
            a.Marcado = gb > 20;
            a.Salvar = () => "";
            a.Aplicar = () =>
            {
                double antes = total();
                int presos = 0;
                foreach (var p in pastas)
                {
                    foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).ToList())
                        try { File.Delete(f); } catch { presos++; }
                    foreach (var d in Directory.EnumerateDirectories(p, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length).ToList())
                        try { Directory.Delete(d, false); } catch { }
                }
                a.Nota = $"liberou {Fmt.GB(antes - total())}" + (presos > 0 ? $" ({presos} arquivo(s) em uso ficaram — feche os jogos e o navegador para apagar tudo)" : "");
            };
            a.Restaurar = s => { };
        }

        static double Tamanho(string dir)
        {
            double s = 0;
            try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) try { s += f.Length; } catch { } } catch { }
            return s;
        }

        // ---------------------------------------------------------------- Microfone
        static void Microfone(List<Ajuste> l, string micCaptou)
        {
            const string g = "Microfone";
            const string cap = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
            var mics = new List<(string guid, string nome, int estado, bool loop)>();
            using (var k = Reg.Open(HKLM, cap))
                if (k != null)
                    foreach (var gid in k.GetSubKeyNames())
                        using (var d = k.OpenSubKey(gid))
                        using (var pr = d?.OpenSubKey("Properties"))
                        {
                            if (d == null) continue;
                            int est = Convert.ToInt32(d.GetValue("DeviceState") ?? 0) & 0xF;
                            if (est == 4) continue;
                            string nome = pr?.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? "Microfone";
                            string placa = pr?.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? "";
                            bool loop = Regex.IsMatch(nome, "Mixagem est|Stereo Mix|What U Hear|Wave Out|Mezcla est", RegexOptions.IgnoreCase);
                            mics.Add((gid.ToLowerInvariant(), placa.Length > 0 ? $"{nome} ({placa})" : nome, est, loop));
                        }
            if (mics.Count == 0) return;
            string IdCom(string guid) => "{0.0.1.00000000}." + guid;
            int Estado(string guid) => (Reg.Int(HKLM, cap + "\\" + guid, "DeviceState") ?? 0) & 0xF;
            string Nome(string id) => mics.FirstOrDefault(m => id != null && id.ToLowerInvariant().EndsWith(m.guid)).nome ?? "nenhum";

            // Microfones desativados → ativar
            bool nenhumAtivo = !mics.Any(m => m.estado == 1 && !m.loop);
            foreach (var m in mics.Where(x => !x.loop))
            {
                var mm = m;
                var a = Novo(l, "mic_ativar:" + m.guid, g, $"Ativar o microfone {m.nome}",
                    "Este microfone está DESATIVADO no Windows, por isso some da lista do Discord e dos jogos. (Mesmo que \"Mostrar dispositivos desativados\" → Ativar, no mmsys.cpl.)");
                a.Alvo = "ativo";
                a.LerAtual = () => { int e = Estado(mm.guid); return e == 2 ? "desativado" : e == 8 ? "ativo (nada plugado)" : e == 1 ? "ativo" : "?"; };
                a.Ok = () => Estado(mm.guid) != 2;
                a.Precisa = m.estado == 2;
                a.Marcado = nenhumAtivo;
                a.Salvar = () => Estado(mm.guid).ToString();
                a.Aplicar = () => Audio.Visivel(IdCom(mm.guid), true);
                a.Restaurar = s => { if (s == "2") Audio.Visivel(IdCom(mm.guid), false); };
            }

            // Microfone padrão: o que captou no teste (ou, se o padrão é a "Mixagem estéreo", o 1º microfone de verdade)
            string padrao = Audio.Padrao(0), padraoCom = Audio.Padrao(2);
            string alvoGuid = micCaptou?.ToLowerInvariant();
            if (alvoGuid == null && padrao != null && mics.Any(m => m.loop && padrao.ToLowerInvariant().EndsWith(m.guid)))
                alvoGuid = mics.FirstOrDefault(m => m.estado == 1 && !m.loop).guid;
            if (alvoGuid != null && mics.Any(m => m.guid == alvoGuid))
            {
                string alvoId = IdCom(alvoGuid);
                var a = Novo(l, "mic_padrao", g, $"Definir {Nome(alvoId)} como microfone padrão",
                    "No teste, foi este microfone que captou sua voz, mas o Windows usa outro como padrão: o Discord e os jogos estão ouvindo o microfone errado. Vira padrão geral e de comunicação. (No Discord, deixe o dispositivo de entrada em \"Padrão\" ou escolha este.)");
                a.Alvo = Nome(alvoId);
                a.LerAtual = () => Nome(Audio.Padrao(0));
                a.Precisa = !(padrao ?? "").ToLowerInvariant().EndsWith(alvoGuid) || !(padraoCom ?? "").ToLowerInvariant().EndsWith(alvoGuid);
                a.Marcado = true;
                a.Ok = () => (Audio.Padrao(0) ?? "").ToLowerInvariant().EndsWith(alvoGuid);
                a.Salvar = () => (Audio.Padrao(0) ?? "") + "|" + (Audio.Padrao(2) ?? "");
                a.Aplicar = () => { for (int r = 0; r < 3; r++) Audio.DefinirPadrao(alvoId, r); };
                a.Restaurar = s =>
                {
                    var p = s.Split('|');
                    if (p[0].Length > 0) { Audio.DefinirPadrao(p[0], 0); Audio.DefinirPadrao(p[0], 1); }
                    if (p.Length > 1 && p[1].Length > 0) Audio.DefinirPadrao(p[1], 2);
                };
            }

            // Mudo e volume do microfone padrão
            if (padrao != null && !mics.Any(m => m.loop && padrao.ToLowerInvariant().EndsWith(m.guid)))
            {
                var (vol, mudo) = Audio.Volume(padrao);
                var a = Novo(l, "mic_mudo", g, $"Tirar o mudo do microfone {Nome(padrao)}",
                    "O microfone padrão está silenciado no Windows: ele funciona, mas ninguém te ouve.");
                a.Alvo = "com som";
                a.LerAtual = () => { var p = Audio.Padrao(0); return p == null ? "?" : Audio.Volume(p).mudo == true ? "no mudo" : "com som"; };
                a.Precisa = mudo == true;
                a.Marcado = true;
                a.Salvar = () => { var p = Audio.Padrao(0); return p + "|" + (Audio.Volume(p).mudo == true ? "1" : "0"); };
                a.Aplicar = () => Audio.MudarMudo(Audio.Padrao(0), false);
                a.Restaurar = s => { var p = s.Split('|'); Audio.MudarMudo(p[0], p[1] == "1"); };

                a = Novo(l, "mic_volume", g, $"Subir o volume do microfone {Nome(padrao)} para 80%",
                    "Com o volume do microfone muito baixo, sua voz chega fraca ou cortando (o Discord pode achar que é ruído e cortar).");
                a.Alvo = "80%";
                a.LerAtual = () => { var p = Audio.Padrao(0); var v = p == null ? null : Audio.Volume(p).vol; return v == null ? "?" : $"{v * 100:0}%"; };
                a.Precisa = vol != null && vol < 0.3f;
                a.Marcado = true;
                a.Ok = () => { var v = Audio.Volume(Audio.Padrao(0)).vol; return v != null && v >= 0.79f; };
                a.Salvar = () => { var p = Audio.Padrao(0); return p + "|" + (Audio.Volume(p).vol ?? 0.8f).ToString(System.Globalization.CultureInfo.InvariantCulture); };
                a.Aplicar = () => Audio.MudarVolume(Audio.Padrao(0), 0.8f);
                a.Restaurar = s => { var p = s.Split('|'); Audio.MudarVolume(p[0], float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)); };
            }

            // Permissão de privacidade
            const string cs = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            Func<string> lerPerm = () =>
                Reg.Str(HKLM, cs, "Value") == "Deny" || Reg.Str(HKCU, cs, "Value") == "Deny" || Reg.Str(HKCU, cs + @"\NonPackaged", "Value") == "Deny" ? "bloqueado" : "liberado";
            var perm = PorRegistro(l, "mic_permissao", g, "Liberar o acesso ao microfone (Privacidade do Windows)",
                "O Windows está proibindo os programas de usar o microfone. Com isso nem Discord, nem jogo, nem navegador conseguem te ouvir, mesmo o microfone funcionando.",
                "liberado", lerPerm,
                new[] { V(HKLM, cs, "Value", RegRaw.S("Allow")), V(HKCU, cs, "Value", RegRaw.S("Allow")), V(HKCU, cs + @"\NonPackaged", "Value", RegRaw.S("Allow")) });
            perm.Precisa = lerPerm() != "liberado";
            perm.Marcado = true;
        }

        // ---------------------------------------------------------------- Programas que abrem com o Windows
        static readonly Regex Essenciais = new Regex("SecurityHealth|Defender|antiv|Avast|AVG|Kaspersky|Norton|McAfee|ESET|Bitdefender|Realtek|RtkAud|RTHDVCPL|NVIDIA|^Nv|AMD|Radeon|igfx|Intel|Waves|MaxxAudio|Nahimic|Dolby|OtimizaPC", RegexOptions.IgnoreCase);

        static void Inicializacao(List<Ajuste> l)
        {
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
            const string aprov = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
            var itens = new List<(string nome, RegistryHive hive, string chave, string valor)>();
            void Ler(RegistryHive hive, RegistryView view, string sub)
            {
                using (var k = Reg.Open(hive, run, view))
                    if (k != null)
                        foreach (var v in k.GetValueNames().Where(x => !string.IsNullOrEmpty(x)))
                            itens.Add((v, hive, aprov + sub, v));
            }
            Ler(HKCU, RegistryView.Registry64, "Run");
            Ler(HKLM, RegistryView.Registry64, "Run");
            Ler(HKLM, RegistryView.Registry32, "Run32");
            foreach (var (hive, pasta) in new[] { (HKCU, Environment.GetFolderPath(Environment.SpecialFolder.Startup)), (HKLM, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)) })
                if (Directory.Exists(pasta))
                    foreach (var f in Directory.GetFiles(pasta).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                        itens.Add((Path.GetFileNameWithoutExtension(f), hive, aprov + "StartupFolder", Path.GetFileName(f)));

            foreach (var it in itens)
            {
                var i = it;
                Func<string> ler = () => { var b = Reg.Get(i.hive, i.chave, i.valor) as byte[]; return b == null || b.Length == 0 || (b[0] & 1) == 0 ? "abre com o Windows" : "não abre"; };
                var a = PorRegistro(l, $"ini:{(i.hive == HKLM ? "M" : "U")}:{i.chave.Substring(aprov.Length)}:{i.valor}", "Programas que abrem com o Windows (marque só o que você não precisa)",
                    $"Não abrir \"{i.nome}\" junto com o Windows",
                    "Cada programa que abre sozinho come RAM e CPU o tempo todo, inclusive durante o jogo. Desativar aqui é igual a desabilitar no Gerenciador de Tarefas → Aplicativos de inicialização: o programa continua instalado e você pode abrir quando quiser.",
                    "não abre", ler,
                    new[]
                    {
                        new ValorReg { H = i.hive, Caminho = i.chave, Nome = i.valor, Novo = () =>
                        {
                            var b = new byte[12];
                            b[0] = 3;
                            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
                            return RegRaw.B(b);
                        } }
                    });
                a.Precisa = ler() != "não abre" && !Essenciais.IsMatch(i.nome);
                a.Marcado = false;
            }
        }

        // =====================================================================================
        // Aplicar / desfazer / ponto de restauração
        // =====================================================================================
        public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OtimizaPC");
        public static string ArqBackup => Path.Combine(Pasta, "backup_ajustes.txt");

        class Guardado { public string Id, Titulo, Estado, Data; }

        static List<Guardado> LerBackup()
        {
            var l = new List<Guardado>();
            if (!File.Exists(ArqBackup)) return l;
            foreach (var linha in File.ReadAllLines(ArqBackup, Encoding.UTF8))
            {
                var p = linha.Split('\t');
                if (p.Length >= 4) l.Add(new Guardado { Id = p[0], Titulo = RegRaw.De64(p[1]), Estado = RegRaw.De64(p[2]), Data = p[3] });
            }
            return l;
        }

        static void GravarBackup(List<Guardado> l)
        {
            Directory.CreateDirectory(Pasta);
            if (l.Count == 0) { try { File.Delete(ArqBackup); } catch { } return; }
            File.WriteAllLines(ArqBackup, l.Select(g => $"{g.Id}\t{RegRaw.Para64(g.Titulo)}\t{RegRaw.Para64(g.Estado)}\t{g.Data}"), new UTF8Encoding(false));
        }

        public static int QuantosGuardados() => LerBackup().Count;

        /// <summary>Aplica os ajustes na ordem do catálogo. Antes de cada um, guarda como estava (só a 1ª vez: o Desfazer volta ao original).</summary>
        public static void Aplicar(IEnumerable<Ajuste> sel, Action<Ajuste> pronto)
        {
            var bk = LerBackup();
            foreach (var a in sel)
            {
                a.Nota = null;
                Guardado novo = null;
                try
                {
                    if (!a.SemDesfazer && !bk.Any(g => g.Id == a.Id))
                    {
                        novo = new Guardado { Id = a.Id, Titulo = a.Titulo, Estado = a.Salvar(), Data = DateTime.Now.ToString("dd/MM/yyyy HH:mm") };
                        bk.Add(novo);
                        GravarBackup(bk);
                    }
                    a.Aplicar();
                    try { a.Atual = a.LerAtual(); } catch { }
                    bool ok = a.Conferir();
                    a.Resultado = !ok ? "⚠ aplicado, mas não mudou" : "✔ " + (a.Nota ?? (a.Reiniciar ? "feito — vale depois de reiniciar" : "feito"));
                    if (ok) a.Precisa = false;
                }
                catch (Exception ex)
                {
                    a.Resultado = "✖ " + Msg(ex);
                    // não mudou nada: não deixa esse item no backup
                    if (novo != null) { bk.Remove(novo); GravarBackup(bk); }
                }
                pronto?.Invoke(a);
            }
        }

        /// <summary>Volta tudo que está no backup, do último para o primeiro.</summary>
        public static List<string> Desfazer(List<Ajuste> catalogo, Action<string> progresso)
        {
            var log = new List<string>();
            var bk = LerBackup();
            for (int i = bk.Count - 1; i >= 0; i--)
            {
                var g = bk[i];
                var a = catalogo.FirstOrDefault(x => x.Id == g.Id);
                if (a == null) { log.Add($"✖ {g.Titulo}: não encontrei mais esse item neste PC"); continue; }
                try
                {
                    a.Restaurar(g.Estado);
                    try { a.Atual = a.LerAtual(); } catch { }
                    a.Resultado = "↺ voltou ao que era";
                    log.Add("↺ " + g.Titulo);
                    bk.RemoveAt(i);
                    GravarBackup(bk);
                }
                catch (Exception ex)
                {
                    a.Resultado = "✖ " + Msg(ex);
                    log.Add($"✖ {g.Titulo}: {Msg(ex)}");
                }
                progresso?.Invoke(g.Titulo);
            }
            GravarBackup(bk);
            return log;
        }

        static string Msg(Exception ex)
        {
            if (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) return "precisa de administrador";
            return ex.Message;
        }

        /// <summary>Cria um ponto de restauração do Windows. Devolve o que aconteceu, em português.</summary>
        public static string PontoDeRestauracao()
        {
            try
            {
                int Contar() => Wmi.Q("SELECT SequenceNumber FROM SystemRestore", @"root\default").Count;
                int antes = Contar();
                using (var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
                {
                    var inp = cls.GetMethodParameters("CreateRestorePoint");
                    inp["Description"] = "OtimizaPC - antes dos ajustes";
                    inp["RestorePointType"] = 12; // MODIFY_SETTINGS
                    inp["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                    var r = cls.InvokeMethod("CreateRestorePoint", inp, null);
                    uint rv = Convert.ToUInt32(r["ReturnValue"]);
                    if (rv != 0) return $"ponto de restauração NÃO criado (a Proteção do Sistema está desligada? código {rv}) — o backup próprio do OtimizaPC continua valendo";
                }
                return Contar() > antes ? "ponto de restauração criado" : "o Windows não criou um ponto novo (já existe um de menos de 24 h) — o backup próprio do OtimizaPC continua valendo";
            }
            catch (Exception ex)
            {
                return "ponto de restauração NÃO criado (" + Msg(ex) + ") — o backup próprio do OtimizaPC continua valendo";
            }
        }

        static (int cod, string saida) Executar(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(30000);
                return (p.ExitCode, o);
            }
        }

        // =====================================================================================
        // Entrada: OtimizaPC.exe --ajustes [--mic <guid>] [--listar | --aplicar id,id | --desfazer] [--sem-admin]
        // =====================================================================================
        public static int Rodar(string[] args)
        {
            bool admin = EhAdmin();
            bool semAdmin = args.Contains("--sem-admin");
            bool cli = args.Contains("--listar") || args.Contains("--aplicar") || args.Contains("--desfazer");
            if (!admin && !semAdmin)
            {
                // Pede administrador (UAC) e abre de novo
                try
                {
                    var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, string.Join(" ", args.Select(Aspas)))
                    { UseShellExecute = true, Verb = "runas" };
                    Process.Start(psi);
                    return 0;
                }
                catch
                {
                    Console.WriteLine("Sem a permissão de administrador não dá para aplicar os ajustes. Nada foi alterado.");
                    if (!cli) { Console.WriteLine("Aperte Enter para fechar."); Console.ReadLine(); }
                    return 1;
                }
            }

            string Arg(string nome) { int i = Array.IndexOf(args, nome); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            string mic = Arg("--mic");

            try { Console.Title = "OtimizaPC — Ajustes"; } catch { }
            Console.WriteLine("Lendo as configurações do PC...");
            var c = new Contexto();
            foreach (Action<Contexto> f in new Action<Contexto>[] { Checks.Sistema, Checks.Ram, Checks.Discos, Checks.Gpu, Checks.Jogos })
                try { f(c); } catch { }
            var cat = Montar(c, mic);

            if (args.Contains("--listar"))
            {
                foreach (var a in cat)
                    Console.WriteLine($"{(a.Precisa ? "*" : " ")}{(a.Marcado ? "M" : " ")}{(a.Admin ? "A" : " ")} {a.Id,-34} {a.Atual} → {a.Alvo}   [{a.Grupo}] {a.Titulo}");
                Console.WriteLine($"\n{cat.Count(a => a.Precisa)} de {cat.Count} precisam. Backup: {QuantosGuardados()} item(ns) em {ArqBackup}");
                return 0;
            }
            if (args.Contains("--aplicar"))
            {
                var ids = (Arg("--aplicar") ?? "").Split(',');
                Aplicar(cat.Where(a => ids.Contains(a.Id)), a => Console.WriteLine($"{a.Id}: {a.Resultado} (agora: {a.Atual})"));
                return 0;
            }
            if (args.Contains("--desfazer"))
            {
                foreach (var linha in Desfazer(cat, null)) Console.WriteLine(linha);
                return 0;
            }

            NativeAj.FreeConsole();
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            System.Windows.Forms.Application.Run(new JanelaAjustes(cat, () => Montar(c, mic), admin));
            return 0;
        }

        static string Aspas(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;
    }

    /// <summary>Lê e grava valores do registro guardando o TIPO, para o desfazer voltar exatamente igual.</summary>
    static class RegRaw
    {
        public static string Para64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        public static string De64(string s) => Encoding.UTF8.GetString(Convert.FromBase64String(s ?? ""));

        public static string D(int v) => "D" + v;
        public static string S(string v) => "S" + Para64(v);
        public static string B(byte[] v) => "B" + Convert.ToBase64String(v);
        public static string M(params string[] v) => "M" + Para64(string.Join("\0", v));

        /// <summary>"-" = o valor não existia.</summary>
        public static string Ler(RegistryHive h, string caminho, string nome, RegistryView view)
        {
            using (var b = RegistryKey.OpenBaseKey(h, view))
            using (var k = b.OpenSubKey(caminho))
            {
                var o = k?.GetValue(nome, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (o == null) return "-";
                switch (k.GetValueKind(nome))
                {
                    case RegistryValueKind.DWord: return "D" + Convert.ToInt32(o);
                    case RegistryValueKind.QWord: return "Q" + Convert.ToInt64(o);
                    case RegistryValueKind.Binary: return "B" + Convert.ToBase64String((byte[])o);
                    case RegistryValueKind.MultiString: return "M" + Para64(string.Join("\0", (string[])o));
                    case RegistryValueKind.ExpandString: return "E" + Para64((string)o);
                    default: return "S" + Para64(o.ToString());
                }
            }
        }

        public static void Gravar(RegistryHive h, string caminho, string nome, string v, RegistryView view)
        {
            using (var b = RegistryKey.OpenBaseKey(h, view))
            {
                if (v == "-")
                {
                    using (var k = b.OpenSubKey(caminho, true)) k?.DeleteValue(nome, false);
                    return;
                }
                using (var k = b.CreateSubKey(caminho, true))
                {
                    string r = v.Substring(1);
                    switch (v[0])
                    {
                        case 'D': k.SetValue(nome, int.Parse(r), RegistryValueKind.DWord); break;
                        case 'Q': k.SetValue(nome, long.Parse(r), RegistryValueKind.QWord); break;
                        case 'B': k.SetValue(nome, Convert.FromBase64String(r), RegistryValueKind.Binary); break;
                        case 'M': { string t = De64(r); k.SetValue(nome, t.Length == 0 ? new string[0] : t.Split('\0'), RegistryValueKind.MultiString); break; }
                        case 'E': k.SetValue(nome, De64(r), RegistryValueKind.ExpandString); break;
                        default: k.SetValue(nome, De64(r), RegistryValueKind.String); break;
                    }
                }
            }
        }
    }

    /// <summary>Core Audio: microfone padrão, mudo, volume, ativar (IPolicyConfig, a mesma interface do painel de Som).</summary>
    static class Audio
    {
        static Checks.IMMDeviceEnumerator En() => (Checks.IMMDeviceEnumerator)new Checks.MMDeviceEnumeratorCom();

        /// <summary>Id do microfone padrão (role 0 = geral, 2 = comunicação).</summary>
        public static string Padrao(int role)
        {
            var en = En();
            try
            {
                if (en.GetDefaultAudioEndpoint(1, role, out var dev) != 0 || dev == null) return null;
                dev.GetId(out string id);
                Marshal.ReleaseComObject(dev);
                return id;
            }
            finally { Marshal.ReleaseComObject(en); }
        }

        static T ComVolume<T>(string id, Func<Checks.IAudioEndpointVolume, T> f)
        {
            if (id == null) throw new Exception("nenhum microfone padrão");
            var en = En();
            try
            {
                if (en.GetDevice(id, out var dev) != 0 || dev == null) throw new Exception("microfone não encontrado");
                try
                {
                    var iid = typeof(Checks.IAudioEndpointVolume).GUID;
                    if (dev.Activate(ref iid, 1, IntPtr.Zero, out object o) != 0 || !(o is Checks.IAudioEndpointVolume vol)) throw new Exception("não consegui abrir o volume do microfone");
                    try { return f(vol); } finally { Marshal.ReleaseComObject(vol); }
                }
                finally { Marshal.ReleaseComObject(dev); }
            }
            finally { Marshal.ReleaseComObject(en); }
        }

        public static (float? vol, bool? mudo) Volume(string id)
        {
            try
            {
                return ComVolume(id, v =>
                {
                    float? x = v.GetMasterVolumeLevelScalar(out float f) == 0 ? f : (float?)null;
                    bool? m = v.GetMute(out bool b) == 0 ? b : (bool?)null;
                    return (x, m);
                });
            }
            catch { return (null, null); }
        }

        public static void MudarMudo(string id, bool mudo) => ComVolume(id, v => { var g = Guid.Empty; return v.SetMute(mudo, ref g); });
        public static void MudarVolume(string id, float nivel) => ComVolume(id, v => { var g = Guid.Empty; return v.SetMasterVolumeLevelScalar(nivel, ref g); });

        public static void DefinirPadrao(string id, int role)
        {
            var pc = (IPolicyConfig)new CPolicyConfigClient();
            try
            {
                int r = pc.SetDefaultEndpoint(id, role);
                if (r != 0) throw new Exception($"o Windows recusou (0x{r:X8})");
            }
            finally { Marshal.ReleaseComObject(pc); }
        }

        public static void Visivel(string id, bool visivel)
        {
            var pc = (IPolicyConfig)new CPolicyConfigClient();
            try
            {
                int r = pc.SetEndpointVisibility(id, visivel ? 1 : 0);
                if (r != 0) throw new Exception($"o Windows recusou (0x{r:X8})");
            }
            finally { Marshal.ReleaseComObject(pc); }
        }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class CPolicyConfigClient { }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr fmt);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr fmt);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr ep, IntPtr mix);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr a, IntPtr b);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr a);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr val);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr val);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }
    }

    static class NativeAj
    {
        [DllImport("powrprof.dll")] public static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] public static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, byte[] buffer, ref uint size);

        public static string NomeDoPlano(Guid g)
        {
            try
            {
                uint n = 0;
                PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref n);
                if (n == 0) return null;
                var b = new byte[n];
                if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref n) != 0) return null;
                return Encoding.Unicode.GetString(b).TrimEnd('\0');
            }
            catch { return null; }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string dev, ref Native.DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] public struct ANIMATIONINFO { public uint cbSize; public int iMinAnimate; }
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint uiParam, IntPtr pv, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint uiParam, int[] pv, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint uiParam, ref ANIMATIONINFO pv, uint flags);

        [DllImport("kernel32.dll")] public static extern bool FreeConsole();
    }
}
