using System.Collections.Generic;
using System.Linq;

namespace OtimizaPC
{
    /// <summary>Ajuste do grupo "Segurança × FPS": desligar a integridade de memória / VBS (com aviso).</summary>
    static partial class Ajustes
    {
        static void Seguranca(List<Ajuste> l)
        {
            const string dg = @"SYSTEM\CurrentControlSet\Control\DeviceGuard";
            const string hv = dg + @"\Scenarios\HypervisorEnforcedCodeIntegrity";

            var w = Wmi.Q("SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard").FirstOrDefault();
            bool rodando = w != null && (w["SecurityServicesRunning"] as uint[] ?? new uint[0]).Contains(2u);
            bool Pedida() => Reg.Int(HKLM, hv, "Enabled") == 1 || Reg.Int(HKLM, dg, "EnableVirtualizationBasedSecurity") == 1;
            if (!rodando && !Pedida()) return;
            // Travada pela UEFI ou por política da empresa: o registro não manda, então nem oferece.
            if (Reg.Int(HKLM, dg, "Locked") == 1 || Reg.Int(HKLM, hv, "Locked") == 1) return;
            if (Reg.Int(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity") == 1) return;

            var a = PorRegistro(l, "vbs", "Segurança × FPS", "Desligar a integridade de memória (VBS / isolamento de núcleo)",
                "É uma proteção do Windows contra drivers maliciosos que roda o tempo todo por baixo do sistema. Custa de 5 a 10% de FPS quando o processador é o gargalo (caso do Overwatch em FPS alto). " +
                "É uma TROCA de segurança por desempenho: vem desligado de propósito, só ligue se entender isso. O Overwatch não exige; alguns jogos e anti-cheats exigem (se algum reclamar, use o Desfazer). " +
                "Só vale depois de reiniciar. Se o PC usa Hyper-V, WSL2 ou Docker, uma parte do VBS pode continuar ligada.",
                "desligada", () => Reg.Int(HKLM, hv, "Enabled") == 1 ? "ligada" : "desligada",
                new[] { V(HKLM, hv, "Enabled", RegRaw.D(0)), V(HKLM, dg, "EnableVirtualizationBasedSecurity", RegRaw.D(0)) });
            a.Precisa = Pedida() || (rodando && Reg.Int(HKLM, hv, "Enabled") == null);
            a.Marcado = false; // decisão da pessoa: nunca vem ligado
            a.Reiniciar = true;
            a.Aviso = "Isso DESLIGA uma proteção do Windows (integridade de memória / VBS).\n\n" +
                      "• Ganho: uns 5 a 10% de FPS quando o processador é o gargalo.\n" +
                      "• Custo: o Windows fica menos protegido contra drivers maliciosos e vírus que atacam o núcleo do sistema.\n" +
                      "• Alguns jogos e anti-cheats exigem essa proteção ligada. O Overwatch não exige.\n" +
                      "• Só vale depois de reiniciar. O \"Desfazer tudo\" religa.\n\n" +
                      "Não recomendado em PC de trabalho ou com dados importantes.\n\nQuer mesmo desligar?";
        }
    }
}
