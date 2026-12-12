using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;

namespace OtimizaPC
{
    static partial class Checks
    {
        class Mic
        {
            public string Id, Guid, Nome, Placa;
            public int Estado;          // 1 ativo, 2 desativado, 4 ausente, 8 desconectado (nada plugado)
            public bool Padrao, PadraoCom;
            public float? Volume; public bool? Mudo;
            public float? Pico;         // teste de captação (0–1)
            public string ErroTeste;
            /// <summary>"Mixagem estéreo" e afins: gravam o som do próprio PC, não são microfone.</summary>
            public bool Loopback => System.Text.RegularExpressions.Regex.IsMatch(Nome ?? "", "Mixagem est|Stereo Mix|What U Hear|Wave Out|Mezcla est", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        // ------------------------------------------------------------------ Áudio e microfone
        public static void Microfone(Contexto c)
        {
            const string area = "Áudio e microfone";
            const RegistryHive HKLM = RegistryHive.LocalMachine, HKCU = RegistryHive.CurrentUser;

            // 1) Serviço de áudio do Windows
            foreach (var (svc, nome) in new[] { ("Audiosrv", "Áudio do Windows"), ("AudioEndpointBuilder", "Construtor de pontos de extremidade de áudio") })
            {
                try
                {
                    using (var s = new ServiceController(svc))
                        if (s.Status != ServiceControllerStatus.Running)
                        {
                            c.Add(area, Nivel.Problema, Impacto.Alto, $"Serviço \"{nome}\" parado",
                                "Sem esse serviço nenhum som (nem microfone) funciona.",
                                "Win + R → services.msc → \"" + nome + "\" → Tipo de inicialização: Automático → Iniciar. Depois reinicie o PC.");
                            return;
                        }
                }
                catch { }
            }

            // 2) Placa de som / driver
            var placas = Wmi.Q("SELECT Name, Status, ConfigManagerErrorCode FROM Win32_SoundDevice");
            var comErro = placas.Where(p => Convert.ToInt32(p["ConfigManagerErrorCode"] ?? 0) != 0).ToList();
            foreach (var p in comErro)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"Driver de som com erro: {Wmi.S(p, "Name")} (código {p["ConfigManagerErrorCode"]})",
                    "O Windows enxerga a placa de som, mas o driver não está funcionando. Microfone e caixas podem sumir.",
                    "Gerenciador de Dispositivos → Controladores de som, vídeo e jogos → botão direito na placa → Desinstalar dispositivo → reiniciar (o Windows reinstala). Se continuar, baixe o driver de áudio no site da placa-mãe.");
            bool temOnboard = placas.Any(p => System.Text.RegularExpressions.Regex.IsMatch(Wmi.S(p, "Name"), "Realtek|High Definition Audio|Áudio de Alta Definição|VIA|Conexant", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            c.Fato("Placas de som", placas.Count == 0 ? "nenhuma" : string.Join("; ", placas.Select(p => Wmi.S(p, "Name"))));

            // 2b) Drivers de áudio: quem fez, versão, data; driver genérico; dispositivo sem driver
            var drivers = Wmi.Q("SELECT DeviceName, DriverProviderName, DriverVersion, DriverDate, DeviceID FROM Win32_PnPSignedDriver WHERE DeviceClass = 'MEDIA'")
                .Where(d => !string.IsNullOrEmpty(Wmi.S(d, "DeviceName"))).ToList();
            var tabDrv = new List<string[]> { new[] { "Dispositivo", "Driver de", "Versão", "Data" } };
            foreach (var d in drivers)
            {
                string data = Wmi.S(d, "DriverDate");
                string dataFmt = data.Length >= 8 ? $"{data.Substring(6, 2)}/{data.Substring(4, 2)}/{data.Substring(0, 4)}" : "";
                tabDrv.Add(new[] { Wmi.S(d, "DeviceName"), Wmi.S(d, "DriverProviderName"), Wmi.S(d, "DriverVersion"), dataFmt });
            }
            var semDriver = Wmi.Q("SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")
                .Where(p => Wmi.S(p, "DeviceID").StartsWith("HDAUDIO", StringComparison.OrdinalIgnoreCase)
                         || System.Text.RegularExpressions.Regex.IsMatch(Wmi.S(p, "Name"), "audio|áudio|som|sound|microfone|microphone", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .ToList();
            foreach (var p in semDriver.Where(p => !comErro.Any(e => Wmi.S(e, "Name") == Wmi.S(p, "Name"))))
                c.Add(area, Nivel.Problema, Impacto.Alto, $"Dispositivo de áudio sem driver funcionando: {Wmi.S(p, "Name")} (código {p["ConfigManagerErrorCode"]})",
                    "Código 28 = driver não instalado; 10 = não conseguiu iniciar; 22 = desativado. Enquanto isso o som/microfone dessa placa não aparece.",
                    "Gerenciador de Dispositivos → botão direito no dispositivo com ⚠ → Atualizar driver → Pesquisar automaticamente. Se não achar: baixe o driver de áudio (Realtek) no site da placa-mãe. Código 22: botão direito → Habilitar.");
            var genericos = drivers.Where(d => Wmi.S(d, "DriverProviderName").StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
                                            && Wmi.S(d, "DeviceID").StartsWith("HDAUDIO\\FUNC_01", StringComparison.OrdinalIgnoreCase)).ToList();
            if (genericos.Count > 0)
                c.Add(area, Nivel.Atencao, Impacto.Medio, "Placa de som usando o driver GENÉRICO da Microsoft",
                    "O Windows trocou (ou nunca instalou) o driver do fabricante — comum depois de queda de energia, reset ou atualização. Com o genérico, a entrada da FRENTE do gabinete e a detecção do plugue costumam falhar, e não existe painel da Realtek para configurar.",
                    "Baixe o driver de áudio no site da placa-mãe (ou \"Realtek High Definition Audio Driver\") e instale; reinicie. Depois, no painel da Realtek, confira a detecção do conector frontal.");
            if (drivers.Count > 0)
                c.Add(area, Nivel.Info, Impacto.Nenhum, $"Drivers de áudio instalados ({drivers.Count})").Tabela = tabDrv;
            else if (placas.Count == 0)
                c.Add(area, Nivel.Problema, Impacto.Alto, "Nenhum driver de áudio instalado",
                    "O Windows não tem nenhuma placa de som funcionando. Depois de tirar a bateria da BIOS, o áudio da placa-mãe pode ter ficado DESLIGADO na BIOS.",
                    "BIOS (Del ao ligar) → \"Onboard Audio\" / \"HD Audio\" / \"Azalia\" → Enabled → salvar (F10). Depois instale o driver de áudio do site da placa-mãe.");

            // 3) Microfones que o Windows conhece (registro MMDevices; nomes e estado)
            var mics = new List<Mic>();
            using (var k = Reg.Open(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture"))
                if (k != null)
                    foreach (var g in k.GetSubKeyNames())
                        using (var d = k.OpenSubKey(g))
                        using (var pr = d?.OpenSubKey("Properties"))
                        {
                            if (d == null) continue;
                            var m = new Mic
                            {
                                Guid = g.ToLowerInvariant(),
                                Estado = Convert.ToInt32(d.GetValue("DeviceState") ?? 0) & 0xF,
                                Nome = pr?.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? "Microfone",
                                Placa = pr?.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? "",
                            };
                            if (m.Estado == 4) continue; // dispositivo removido há tempos (fone USB antigo etc.)
                            mics.Add(m);
                        }

            // 4) Padrão, volume, mudo (COM do Windows)
            IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                foreach (var (role, com) in new[] { (0, false), (2, true) }) // eConsole, eCommunications
                    if (en.GetDefaultAudioEndpoint(1, role, out var dev) == 0 && dev != null)
                    {
                        dev.GetId(out string id);
                        var m = mics.FirstOrDefault(x => id.ToLowerInvariant().EndsWith(x.Guid));
                        if (m != null) { if (com) m.PadraoCom = true; else m.Padrao = true; }
                        Marshal.ReleaseComObject(dev);
                    }
                foreach (var m in mics.Where(x => x.Estado == 1))
                {
                    if (en.GetDevice("{0.0.1.00000000}." + m.Guid, out var dev) != 0 || dev == null) continue;
                    m.Id = "{0.0.1.00000000}." + m.Guid;
                    var iid = typeof(IAudioEndpointVolume).GUID;
                    if (dev.Activate(ref iid, 1, IntPtr.Zero, out object o) == 0 && o is IAudioEndpointVolume vol)
                    {
                        if (vol.GetMasterVolumeLevelScalar(out float v) == 0) m.Volume = v;
                        if (vol.GetMute(out bool mu) == 0) m.Mudo = mu;
                        Marshal.ReleaseComObject(vol);
                    }
                    Marshal.ReleaseComObject(dev);
                }
            }
            catch { }

            // 5) Permissão de privacidade
            string Consent(RegistryHive h, string sub) => Reg.Str(h, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone" + sub, "Value");
            bool negadoPc = Consent(HKLM, "") == "Deny";
            bool negadoUser = Consent(HKCU, "") == "Deny";
            bool negadoDesktop = Consent(HKCU, @"\NonPackaged") == "Deny";
            string priv = Win.Onze ? "Configurações → Privacidade e segurança → Microfone" : "Configurações → Privacidade → Microfone";
            if (negadoPc || negadoUser)
                c.Add(area, Nivel.Problema, Impacto.Alto, "O acesso ao microfone está BLOQUEADO no Windows",
                    "Com isso nenhum programa (Discord, jogo, navegador) consegue ouvir o microfone, mesmo ele funcionando.",
                    priv + " → ligar \"Acesso ao microfone\" / \"Permitir que aplicativos acessem o microfone\".");
            else if (negadoDesktop)
                c.Add(area, Nivel.Problema, Impacto.Alto, "Programas comuns (Discord, jogos) estão proibidos de usar o microfone",
                    "A permissão para \"aplicativos da área de trabalho\" está desligada — é ela que vale para Discord, Steam, jogos e navegador.",
                    priv + " → lá embaixo, ligar \"Permitir que aplicativos da área de trabalho acessem o microfone\".");
            else
                c.Add(area, Nivel.Ok, Impacto.Nenhum, "Permissão de microfone liberada para os programas");

            // 6) Teste de captação: grava de todos os microfones ativos ao mesmo tempo
            var ativos = mics.Where(m => m.Estado == 1 && m.Id != null && !m.Loopback).ToList();
            if (ativos.Count > 0 && en != null && !negadoPc && !negadoUser)
            {
                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("     >>> TESTE DO MICROFONE: quando aparecer FALE, conte de 1 a 10 em voz normal <<<");
                try { Console.Beep(880, 250); } catch { }
                for (int i = 3; i >= 1; i--) { Console.Write($"     {i}... "); Thread.Sleep(1000); }
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(" FALE AGORA ");
                Console.ResetColor();
                try { Console.Beep(1320, 200); } catch { }
                TestarCaptacao(en, ativos, 6000);
                Console.Write("  ");
            }
            if (en != null) Marshal.ReleaseComObject(en);

            // 7) Conclusões
            var tabela = new List<string[]> { new[] { "Microfone", "Entrada", "Estado", "Padrão", "Volume", "Teste (você falando)" } };
            foreach (var m in mics.OrderByDescending(x => x.Padrao).ThenBy(x => x.Estado))
                tabela.Add(new[]
                {
                    m.Nome, m.Placa,
                    m.Loopback ? (m.Estado == 1 ? "ativo (grava o som do PC, não é microfone)" : "grava o som do PC, não é microfone") : m.Estado == 1 ? "ativo" : m.Estado == 2 ? "DESATIVADO" : m.Estado == 8 ? "nada plugado" : "?",
                    m.Padrao && m.PadraoCom ? "sim" : m.Padrao ? "sim (geral)" : m.PadraoCom ? "só comunicação" : "",
                    m.Volume == null ? "" : (m.Mudo == true ? "MUDO · " : "") + $"{m.Volume * 100:0}%",
                    m.ErroTeste != null ? m.ErroTeste : m.Pico == null ? "" : Nivelzinho(m.Pico.Value),
                });

            if (mics.Count == 0)
            {
                c.Add(area, Nivel.Problema, Impacto.Alto, "O Windows não conhece NENHUM microfone",
                    placas.Count == 0 || !temOnboard
                        ? "Nem a placa de som da placa-mãe aparece. Depois de um reset da BIOS (tirar a bateria) ou queda de energia, o áudio onboard pode ter ficado desligado na BIOS, ou o driver sumiu."
                        : "A placa de som existe, mas nenhuma entrada de microfone aparece — normalmente é driver.",
                    "1) Entre na BIOS (Del ao ligar) → procure \"Onboard Audio\", \"HD Audio\" ou \"Azalia\" → Enabled; se tiver \"Front Panel Type\", teste HD Audio e AC97. " +
                    "2) Gerenciador de Dispositivos → desinstalar a placa de som → reiniciar. 3) Instale o driver de áudio do site da placa-mãe.");
                return;
            }

            var desativados = mics.Where(m => m.Estado == 2 && !m.Loopback).ToList();
            var desplugados = mics.Where(m => m.Estado == 8 && !m.Loopback).ToList();
            var padrao = mics.FirstOrDefault(m => m.Padrao);
            if (padrao != null && padrao.Loopback)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"O \"microfone\" padrão é a {padrao.Nome}",
                    "Isso não é microfone: grava o som que sai do PC. Os outros ouvem o seu jogo/música, e não a sua voz.",
                    "Win + R → mmsys.cpl → Gravação → botão direito no microfone de verdade → Definir como dispositivo padrão.");

            if (ativos.Count == 0 && desativados.Count > 0)
                c.Add(area, Nivel.Problema, Impacto.Alto, $"Microfone DESATIVADO no Windows ({string.Join(", ", desativados.Select(m => m.Nome))})",
                    "O Windows tem o microfone, mas ele foi desativado — assim ele some da lista do Discord e dos jogos.",
                    "Win + R → mmsys.cpl → aba Gravação → botão direito no espaço vazio → \"Mostrar dispositivos desativados\" → botão direito no microfone → Ativar → Definir como dispositivo padrão.");
            else if (desativados.Count > 0)
                c.Add(area, Nivel.Info, Impacto.Baixo, $"{desativados.Count} microfone(s) desativado(s): {string.Join(", ", desativados.Select(m => m.Nome))}",
                    "Se o microfone que você usa é um desses, ative-o.",
                    "Win + R → mmsys.cpl → Gravação → botão direito → \"Mostrar dispositivos desativados\" → Ativar.");

            if (ativos.Count == 0 && desplugados.Count > 0)
                c.Add(area, Nivel.Problema, Impacto.Alto, "O Windows não detecta NADA plugado na entrada de microfone",
                    $"Entradas existentes, todas vazias: {string.Join(", ", desplugados.Select(m => m.Nome))}. Ou o plugue está na entrada errada, ou a entrada da frente do gabinete parou (comum depois de reset da BIOS).",
                    "1) Use a entrada ROSA de TRÁS do PC (direto na placa-mãe). 2) Fone com UM plugue só (de celular) precisa de adaptador P3 → P2 (fone + microfone). " +
                    "3) Se atrás funciona e na frente não: BIOS → \"Front Panel Type\" → troque HD Audio ↔ AC97. 4) Painel da Realtek (se tiver) → configurações do conector → desmarcar \"Desativar detecção de conector do painel frontal\" (ou marcar, se estiver desmarcado).");

            if (padrao != null && padrao.Estado == 1)
            {
                if (padrao.Mudo == true)
                    c.Add(area, Nivel.Problema, Impacto.Alto, $"O microfone padrão está no MUDO ({padrao.Nome})",
                        "Ele está ligado, mas silenciado no Windows — ninguém te ouve.",
                        "Win + R → mmsys.cpl → Gravação → duplo clique no microfone → aba Níveis → clique no alto-falante riscado para tirar o mudo.");
                else if (padrao.Volume < 0.15f)
                    c.Add(area, Nivel.Problema, Impacto.Alto, $"Volume do microfone quase zerado ({padrao.Volume * 100:0}%)",
                        "Com o volume tão baixo o som chega mudo para os outros.",
                        "Win + R → mmsys.cpl → Gravação → duplo clique no microfone → aba Níveis → 80–100%.");
            }
            else if (ativos.Count > 0)
                c.Add(area, Nivel.Atencao, Impacto.Medio, "Nenhum microfone definido como padrão",
                    "Programas que usam \"Padrão\" (Discord, jogos) ficam sem microfone.",
                    "Win + R → mmsys.cpl → Gravação → botão direito no microfone certo → Definir como dispositivo padrão.");

            // Resultado do teste
            var testados = ativos.Where(m => m.Pico != null).ToList();
            if (testados.Count > 0)
            {
                var comSom = testados.Where(m => m.Pico >= 0.02f).OrderByDescending(m => m.Pico).ToList();
                if (comSom.Count > 0) c.MicCaptou = comSom[0].Guid;
                if (comSom.Count == 0)
                    c.Add(area, Nivel.Problema, Impacto.Alto, "No teste, NENHUM microfone captou som",
                        "O programa gravou 6 segundos de todos os microfones ativos e só veio silêncio. Se você falou durante o teste, o som não está chegando: plugue na entrada errada, fio/fone com defeito, mudo no próprio fone (botão ou chave no cabo) ou entrada da frente do gabinete parada. (Se você não falou no teste, rode de novo falando.)",
                        "1) Confira o botão/chave de mudo no fio do fone. 2) Plugue na entrada ROSA de TRÁS. 3) Teste o fone no celular para saber se é ele. 4) Se a entrada da frente parou depois do reset da BIOS: BIOS → \"Front Panel Type\" HD Audio ↔ AC97.");
                else if (padrao != null && !comSom.Contains(padrao))
                    c.Add(area, Nivel.Problema, Impacto.Alto, $"O microfone que capta som NÃO é o padrão",
                        $"No teste, quem captou sua voz foi \"{comSom[0].Nome}\" ({comSom[0].Placa}), mas o Windows usa \"{padrao.Nome}\" como padrão — o Discord e os jogos estão ouvindo o microfone errado.",
                        $"Win + R → mmsys.cpl → Gravação → botão direito em \"{comSom[0].Nome}\" → Definir como dispositivo padrão (e também \"dispositivo de comunicação padrão\"). No Discord: Configurações → Voz e vídeo → Dispositivo de entrada → escolha esse.");
                else if (comSom[0].Pico < 0.08f)
                    c.Add(area, Nivel.Atencao, Impacto.Medio, $"Microfone capta, mas muito baixo ({comSom[0].Nome})",
                        "A voz chegou fraca no teste. Os outros te ouvem baixo ou cortando (o Discord pode achar que é ruído).",
                        "mmsys.cpl → Gravação → microfone → Níveis: volume 100% e, se aparecer, \"Aumento de microfone\" +10 dB. Aproxime o microfone da boca.");
                else
                    c.Add(area, Nivel.Ok, Impacto.Nenhum, $"Microfone funcionando — captou sua voz no teste ({comSom[0].Nome})",
                        "Se mesmo assim ninguém te ouve, o problema está no programa: no Discord, Configurações → Voz e vídeo → Dispositivo de entrada → escolha este microfone (em vez de \"Padrão\") e use \"Vamos verificar\".");
            }

            var info = c.Add(area, Nivel.Info, Impacto.Nenhum, $"Microfones que o Windows conhece ({mics.Count})",
                "\"nada plugado\" = a entrada existe mas o Windows não sente nenhum plugue nela. O teste mostra o nível mais alto captado enquanto você falava.");
            info.Tabela = tabela;
            c.Fato("Microfone padrão", padrao == null ? "nenhum" : $"{padrao.Nome} ({padrao.Placa})" + (padrao.Mudo == true ? " — MUDO" : padrao.Volume != null ? $" — volume {padrao.Volume * 100:0}%" : ""));
        }

        static string Nivelzinho(float pico)
        {
            int barras = (int)Math.Round(Math.Min(1f, pico * 2) * 10);
            string b = new string('█', barras) + new string('░', 10 - barras);
            string t = pico < 0.02f ? "silêncio" : pico < 0.08f ? "baixo" : "bom";
            return $"{b} {pico * 100:0}% ({t})";
        }

        /// <summary>Abre a captura de todos os microfones ao mesmo tempo e guarda o pico de cada um.</summary>
        static void TestarCaptacao(IMMDeviceEnumerator en, List<Mic> mics, int ms)
        {
            var abertos = new List<(Mic m, IAudioClient cli, IAudioCaptureClient cap, bool flt, int bits, int canais)>();
            foreach (var m in mics)
            {
                IMMDevice dev = null;
                try
                {
                    if (en.GetDevice(m.Id, out dev) != 0) { m.ErroTeste = "não abriu"; continue; }
                    var iid = typeof(IAudioClient).GUID;
                    if (dev.Activate(ref iid, 1, IntPtr.Zero, out object o) != 0) { m.ErroTeste = "não abriu"; continue; }
                    var cli = (IAudioClient)o;
                    cli.GetMixFormat(out IntPtr pf);
                    short tag = Marshal.ReadInt16(pf, 0);
                    int canais = Marshal.ReadInt16(pf, 2);
                    int bits = Marshal.ReadInt16(pf, 14);
                    bool flt = tag == 3 || (tag == unchecked((short)0xFFFE) && new Guid(ReadBytes(pf + 24, 16)) == new Guid("00000003-0000-0010-8000-00aa00389b71"));
                    int hr = cli.Initialize(0, 0, 2_000_000, 0, pf, IntPtr.Zero); // compartilhado, buffer 200 ms
                    Marshal.FreeCoTaskMem(pf);
                    if (hr != 0) { m.ErroTeste = hr == unchecked((int)0x8889000A) ? "em uso por outro programa" : $"não abriu (0x{hr:X8})"; continue; }
                    var ciid = typeof(IAudioCaptureClient).GUID;
                    cli.GetService(ref ciid, out object oc);
                    cli.Start();
                    m.Pico = 0;
                    abertos.Add((m, cli, (IAudioCaptureClient)oc, flt, bits, canais));
                }
                catch (Exception ex) { m.ErroTeste = "não abriu (" + ex.GetType().Name + ")"; }
                finally { if (dev != null) Marshal.ReleaseComObject(dev); }
            }

            var sw = Stopwatch.StartNew();
            long proxPonto = 0;
            while (sw.ElapsedMilliseconds < ms)
            {
                foreach (var a in abertos)
                {
                    while (a.cap.GetNextPacketSize(out uint pac) == 0 && pac > 0)
                    {
                        if (a.cap.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _) != 0) break;
                        if ((flags & 0x2) == 0 && data != IntPtr.Zero) // 0x2 = silêncio
                        {
                            int n = (int)frames * a.canais;
                            float pico = a.m.Pico ?? 0;
                            if (a.flt && a.bits == 32)
                            {
                                var buf = new float[n]; Marshal.Copy(data, buf, 0, n);
                                foreach (var s in buf) { float v = Math.Abs(s); if (v > pico) pico = v; }
                            }
                            else if (a.bits == 16)
                            {
                                var buf = new short[n]; Marshal.Copy(data, buf, 0, n);
                                foreach (var s in buf) { float v = Math.Abs(s / 32768f); if (v > pico) pico = v; }
                            }
                            else if (a.bits == 32)
                            {
                                var buf = new int[n]; Marshal.Copy(data, buf, 0, n);
                                foreach (var s in buf) { float v = Math.Abs(s / 2147483648f); if (v > pico) pico = v; }
                            }
                            a.m.Pico = Math.Min(1f, pico);
                        }
                        a.cap.ReleaseBuffer(frames);
                    }
                }
                if (sw.ElapsedMilliseconds >= proxPonto) { Console.Write("."); proxPonto += 500; }
                Thread.Sleep(20);
            }
            foreach (var a in abertos)
            {
                try { a.cli.Stop(); } catch { }
                Marshal.ReleaseComObject(a.cap);
                Marshal.ReleaseComObject(a.cli);
            }
        }

        static byte[] ReadBytes(IntPtr p, int n) { var b = new byte[n]; Marshal.Copy(p, b, 0, n); return b; }

        // ---------------- COM do áudio do Windows (Core Audio)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long def, out long min);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devPos, out ulong qpcPos);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }
    }
}
