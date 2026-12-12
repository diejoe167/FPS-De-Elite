using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

namespace OtimizaPC
{
    enum Nivel { Problema, Atencao, Ok, Info }
    enum Impacto { Alto, Medio, Baixo, Nenhum }

    /// <summary>Um item do diagnóstico: o que foi visto, por que importa e como resolver.</summary>
    class Achado
    {
        public string Area;
        public Nivel Nivel;
        public Impacto Impacto;
        public string Titulo;
        public string PorQue;
        public string ComoResolver;
        public List<string[]> Tabela; // 1ª linha = cabeçalho
    }

    class Contexto
    {
        public readonly List<Achado> Achados = new List<Achado>();
        public readonly List<KeyValuePair<string, string>> Fatos = new List<KeyValuePair<string, string>>();

        // dados compartilhados entre as etapas
        public bool Notebook;
        public double RamGB;
        public double LivreC = -1;
        public readonly Dictionary<char, string> TipoDisco = new Dictionary<char, string>();
        public readonly Dictionary<char, string> NomeDisco = new Dictionary<char, string>();
        public string GpuNome = "";
        public double VramGB;
        public bool TemDedicada;
        public int HzPrincipal;
        public string CpuNome = "";
        public bool CpuIntel, CpuAmd;
        public int CpuGeracao = -1;   // Intel Core: 2..14 (Core Ultra = 15); AMD Ryzen: 1..9 (série)
        public bool CpuAntiga;
        public string PlacaMae = "", Chipset = "";
        public double CacheGB = -1;
        public double PcieGenMax, PcieLargura;
        public int PcieLarguraNativa;
        public double BarMB = -1;
        public readonly List<string> NomesJogos = new List<string>();
        public readonly List<KeyValuePair<string, string>> PastasJogos = new List<KeyValuePair<string, string>>(); // nome → pasta
        public bool DuasGpus;
        public readonly List<LinhaComparacao> Comparacao = new List<LinhaComparacao>();
        public string RefNome, RefData;   // dedicada + integrada ativas (notebook ou desktop com vídeo integrado ligado)

        public Achado Add(string area, Nivel n, Impacto i, string titulo, string porQue = null, string como = null)
        {
            var a = new Achado { Area = area, Nivel = n, Impacto = i, Titulo = titulo, PorQue = porQue, ComoResolver = como };
            Achados.Add(a);
            return a;
        }

        public void Fato(string k, string v) => Fatos.Add(new KeyValuePair<string, string>(k, v));

        /// <summary>Barras do painel "Uso agora" (pct 0–100; texto ao lado).</summary>
        public readonly List<Medidor> Medidores = new List<Medidor>();
        public void Medir(string rotulo, double pct, string texto) =>
            Medidores.Add(new Medidor { Rotulo = rotulo, Pct = Math.Max(0, Math.Min(100, pct)), Texto = texto });

        /// <summary>Saída do nvidia-smi (null se não houver placa NVIDIA).</summary>
        public Dictionary<string, string> Nvidia;
    }

    class Medidor { public string Rotulo; public double Pct; public string Texto; }

    static class Wmi
    {
        public static List<ManagementBaseObject> Q(string query, string scope = @"root\cimv2")
        {
            var l = new List<ManagementBaseObject>();
            try
            {
                using (var s = new ManagementObjectSearcher(scope, query))
                    foreach (var o in s.Get()) l.Add(o);
            }
            catch { }
            return l;
        }

        public static string S(ManagementBaseObject o, string p)
        {
            try { return o[p]?.ToString() ?? ""; } catch { return ""; }
        }

        public static double D(ManagementBaseObject o, string p)
        {
            try { var v = o[p]; return v == null ? 0 : Convert.ToDouble(v); } catch { return 0; }
        }
    }

    static class Reg
    {
        public static RegistryKey Open(RegistryHive h, string path, RegistryView v = RegistryView.Registry64)
        {
            try { return RegistryKey.OpenBaseKey(h, v).OpenSubKey(path); } catch { return null; }
        }

        public static object Get(RegistryHive h, string path, string name, RegistryView v = RegistryView.Registry64)
        {
            try
            {
                using (var k = Open(h, path, v)) return k?.GetValue(name);
            }
            catch { return null; }
        }

        public static string Str(RegistryHive h, string path, string name, RegistryView v = RegistryView.Registry64)
            => Get(h, path, name, v)?.ToString();

        public static int? Int(RegistryHive h, string path, string name, RegistryView v = RegistryView.Registry64)
        {
            var o = Get(h, path, name, v);
            if (o is int i) return i;
            if (o is long l) return (int)l;
            return null;
        }
    }

    static class Native
    {
        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable,
                SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool K32GetPerformanceInfo(out PERFORMANCE_INFORMATION pi, uint cb);

        public class Perf { public double CommitTotal, CommitLimit, CommitPeak, PhysTotal, PhysAvail; }

        // ---- Energia: valor EFETIVO das configurações (inclui os padrões, que o registro não guarda)
        [DllImport("powrprof.dll")]
        static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")]
        static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")]
        static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr p);

        public static Guid? PlanoAtivo()
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0 || p == IntPtr.Zero) return null;
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { LocalFree(p); }
        }

        /// <summary>Lê uma configuração do plano (na tomada ou na bateria). null = não existe neste PC.</summary>
        public static uint? Energia(Guid plano, string sub, string setting, bool tomada = true)
        {
            Guid s = new Guid(sub), k = new Guid(setting);
            uint r = tomada ? PowerReadACValueIndex(IntPtr.Zero, ref plano, ref s, ref k, out var v)
                            : PowerReadDCValueIndex(IntPtr.Zero, ref plano, ref s, ref k, out v);
            return r == 0 ? v : (uint?)null;
        }

        // ---- Firmware: 1 = BIOS antiga (Legacy/CSM), 2 = UEFI
        [DllImport("kernel32.dll")]
        static extern bool GetFirmwareType(out int tipo);
        public static int TipoFirmware() { try { return GetFirmwareType(out int t) ? t : 0; } catch { return 0; } }

        // ---- CPU total: duas leituras do GetSystemTimes
        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        public static (long idle, long total) TemposCpu()
        {
            GetSystemTimes(out var i, out var k, out var u);
            return (i, k + u); // kernel já inclui o idle
        }

        /// <summary>Memória confirmada (commit), em bytes. Não depende de contador de desempenho localizado.</summary>
        public static Perf Desempenho()
        {
            K32GetPerformanceInfo(out var pi, (uint)Marshal.SizeOf(typeof(PERFORMANCE_INFORMATION)));
            double pg = pi.PageSize.ToUInt64();
            return new Perf
            {
                CommitTotal = pi.CommitTotal.ToUInt64() * pg,
                CommitLimit = pi.CommitLimit.ToUInt64() * pg,
                CommitPeak = pi.CommitPeak.ToUInt64() * pg,
                PhysTotal = pi.PhysicalTotal.ToUInt64() * pg,
                PhysAvail = pi.PhysicalAvailable.ToUInt64() * pg,
            };
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency,
                dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2,
                dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE dd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE dm);

        public static DISPLAY_DEVICE NovoDD() { var d = new DISPLAY_DEVICE(); d.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)); return d; }
        public static DEVMODE NovoDM() { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); return d; }
    }

    static class Fmt
    {
        public static string Duracao(TimeSpan t)
        {
            if (t.TotalDays >= 1) return $"{(int)t.TotalDays} dia(s) e {t.Hours} h";
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours} h {t.Minutes} min";
            return $"{t.Minutes} min";
        }

        public static string GB(double v) => v >= 100 ? $"{v:0} GB" : $"{v:0.0} GB";
    }
}
