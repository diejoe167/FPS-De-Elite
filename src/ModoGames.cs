using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace OtimizaPC
{
    /// <summary>
    /// Modo Games: deixa o PC no máximo antes de jogar e o "Voltar" restaura EXATAMENTE o que estava antes
    /// (cada item guarda o valor antigo em backup_modo_games.txt; o arquivo existir = modo ligado).
    /// Não mexe em: clipes da NVIDIA, Discord, Spotify, impressora, busca, antivírus/SmartScreen, download da Steam, notificações.
    /// </summary>
    static partial class Ajustes
    {
        public static string ArqModoGames => Path.Combine(Pasta, "backup_modo_games.txt");
        public static bool ModoGamesLigado => File.Exists(ArqModoGames);

        static List<Ajuste> ItensModoGames()
        {
            var c = new Contexto();
            var l = new List<Ajuste>();
            var tmp = new List<Ajuste>();

            // Energia: plano Alto desempenho + CPU sem economia (o plano vem antes: os outros mexem no plano ativo)
            Energia(tmp, c);
            l.AddRange(tmp.Where(a => a.Id == "plano" || a.Id == "cpu_min"));
            if (Native.PlanoAtivo() is Guid g0 && Native.Energia(g0, SubCpu, CpMinCores) != null)
            {
                var a = Novo(l, "cpminnucleos", "Energia", "Núcleos do processador sempre acordados (100%)", "");
                a.Admin = true;
                a.Alvo = "100%";
                a.LerAtual = () => { var x = Native.PlanoAtivo(); var v = x == null ? null : Native.Energia(x.Value, SubCpu, CpMinCores); return v == null ? "?" : $"{v}%"; };
                a.Salvar = () => { var x = Native.PlanoAtivo().Value; return x + "|" + Native.Energia(x, SubCpu, CpMinCores); };
                a.Aplicar = () => EscreverEnergia(Native.PlanoAtivo().Value, SubCpu, CpMinCores, 100);
                a.Restaurar = s => { var p = s.Split('|'); if (p.Length == 2 && uint.TryParse(p[1], out uint v)) EscreverEnergia(new Guid(p[0]), SubCpu, CpMinCores, v); };
            }

            // Prioridade para o jogo
            tmp.Clear();
            WindowsJogos(tmp, c);
            l.AddRange(tmp.Where(a => a.Id == "modo_jogo" || a.Id == "agendamento" || a.Id == "gravacao" || a.Id == "gamedvr"));
            const string mm = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
            PorRegistro(l, "jogos_prioridade", "Prioridade", "Tarefa \"Games\" do Windows com prioridade alta (processador e placa de vídeo)", "",
                "alta", () => Reg.Str(RegistryHive.LocalMachine, mm + @"\Tasks\Games", "Scheduling Category") == "High" ? "alta" : "normal",
                new[]
                {
                    V(RegistryHive.LocalMachine, mm + @"\Tasks\Games", "GPU Priority", RegRaw.D(8)),
                    V(RegistryHive.LocalMachine, mm + @"\Tasks\Games", "Priority", RegRaw.D(6)),
                    V(RegistryHive.LocalMachine, mm + @"\Tasks\Games", "Scheduling Category", RegRaw.S("High")),
                });
            PorRegistro(l, "rede_resposta", "Prioridade", "Sem limite de rede para jogos e resposta do sistema no máximo", "",
                "ligado", () => Reg.Int(RegistryHive.LocalMachine, mm, "SystemResponsiveness") == 0 ? "ligado" : "desligado",
                new[] { V(RegistryHive.LocalMachine, mm, "NetworkThrottlingIndex", RegRaw.D(-1)), V(RegistryHive.LocalMachine, mm, "SystemResponsiveness", RegRaw.D(0)) });

            // Mouse e teclado
            tmp.Clear();
            Mouse(tmp);
            l.AddRange(tmp);
            const string ac = @"Control Panel\Accessibility";
            PorRegistro(l, "teclas", "Mouse e teclado", "Desligar os atalhos de teclas de aderência / filtro / alternância (Shift 5×)", "",
                "desligados", () => Reg.Str(RegistryHive.CurrentUser, ac + @"\StickyKeys", "Flags") == "506" ? "desligados" : "ligados",
                new[]
                {
                    V(RegistryHive.CurrentUser, ac + @"\StickyKeys", "Flags", RegRaw.S("506")),
                    V(RegistryHive.CurrentUser, ac + @"\Keyboard Response", "Flags", RegRaw.S("122")),
                    V(RegistryHive.CurrentUser, ac + @"\ToggleKeys", "Flags", RegRaw.S("58")),
                }, TeclasAoVivo);

            // Pausar Windows Update e tarefas de fundo (o Voltar religa só os que estavam rodando)
            foreach (var (svc, nome) in new[] { ("wuauserv", "Windows Update"), ("DoSvc", "Otimização de entrega (downloads do Windows Update)"), ("SysMain", "SysMain (pré-carregamento)"), ("DiagTrack", "Telemetria do Windows") })
            {
                var a = Novo(l, "svc:" + svc, "Tarefas de fundo", $"Pausar: {nome}", "");
                a.Admin = true;
                a.Alvo = "parado";
                a.LerAtual = () => Rodando(svc) ? "rodando" : "parado";
                a.Ok = () => true; // alguns o Windows religa sozinho; não é erro
                a.Salvar = () => Rodando(svc) ? "1" : "0";
                a.Aplicar = () =>
                {
                    using (var s = new ServiceController(svc))
                        if (s.Status == ServiceControllerStatus.Running && s.CanStop)
                        {
                            s.Stop();
                            s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                        }
                };
                a.Restaurar = s =>
                {
                    if (s != "1") return;
                    using (var sc = new ServiceController(svc))
                        if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                };
            }

            // Explorer (barra de tarefas/pastas) com prioridade menor que o jogo
            {
                var a = Novo(l, "explorer", "Tarefas de fundo", "Explorer com prioridade menor que o jogo", "");
                a.Alvo = "abaixo do normal";
                a.LerAtual = () => { var p = Process.GetProcessesByName("explorer").FirstOrDefault(); try { return p == null ? "?" : p.PriorityClass == ProcessPriorityClass.BelowNormal ? "abaixo do normal" : p.PriorityClass.ToString(); } catch { return "?"; } };
                a.Salvar = () => { var p = Process.GetProcessesByName("explorer").FirstOrDefault(); try { return p?.PriorityClass.ToString() ?? "Normal"; } catch { return "Normal"; } };
                a.Aplicar = () => { foreach (var p in Process.GetProcessesByName("explorer")) p.PriorityClass = ProcessPriorityClass.BelowNormal; };
                a.Restaurar = s =>
                {
                    var pr = Enum.TryParse(s, out ProcessPriorityClass x) ? x : ProcessPriorityClass.Normal;
                    foreach (var p in Process.GetProcessesByName("explorer")) try { p.PriorityClass = pr; } catch { }
                };
            }
            return l;
        }

        const string CpMinCores = "0cc5b647-c1df-4637-891a-dec35c318583";

        static bool Rodando(string svc)
        {
            try { using (var s = new ServiceController(svc)) return s.Status == ServiceControllerStatus.Running; } catch { return false; }
        }

        /// <summary>Aplica na hora os atalhos de acessibilidade gravados no registro.</summary>
        static void TeclasAoVivo()
        {
            const string ac = @"Control Panel\Accessibility";
            uint F(string k) => uint.TryParse(Reg.Str(RegistryHive.CurrentUser, ac + "\\" + k, "Flags"), out uint v) ? v : 0;
            var sk = new uint[] { 8, F("StickyKeys") };
            NativeMg.SystemParametersInfo(0x003B, 8, sk, 0x3);          // SPI_SETSTICKYKEYS
            var tk = new uint[] { 8, F("ToggleKeys") };
            NativeMg.SystemParametersInfo(0x0035, 8, tk, 0x3);          // SPI_SETTOGGLEKEYS
            var fk = new uint[6]; fk[0] = 24;
            NativeMg.SystemParametersInfo(0x0032, 24, fk, 0);           // SPI_GETFILTERKEYS
            fk[1] = F("Keyboard Response");
            NativeMg.SystemParametersInfo(0x0033, 24, fk, 0x3);         // SPI_SETFILTERKEYS
        }

        /// <summary>Liga o Modo Games. Devolve o resultado de cada item.</summary>
        public static List<Ajuste> LigarModoGames()
        {
            var itens = ItensModoGames();
            if (ModoGamesLigado) { foreach (var a in itens) a.Resultado = "já estava ligado"; return itens; }
            Aplicar(itens, null, ArqModoGames);
            if (!File.Exists(ArqModoGames)) { Directory.CreateDirectory(Pasta); File.WriteAllText(ArqModoGames, ""); }
            return itens;
        }

        /// <summary>Volta tudo ao que era antes do Modo Games.</summary>
        public static List<string> VoltarModoGames()
        {
            if (!ModoGamesLigado) return new List<string> { "O Modo Games não estava ligado: nada para voltar." };
            var log = Desfazer(ItensModoGames(), null, ArqModoGames);
            if (QuantosGuardados(ArqModoGames) == 0) try { File.Delete(ArqModoGames); } catch { }
            return log;
        }
    }

    static class NativeMg
    {
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint uiParam, uint[] pv, uint flags);
    }
}
