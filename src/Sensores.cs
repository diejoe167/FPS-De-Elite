using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OtimizaPC
{
    /// <summary>O que o PC estava fazendo num segundo da medição. NaN = este PC não informa.</summary>
    class Amostra
    {
        public double Placa = double.NaN;        // % da placa de vídeo em uso
        public double ThreadJogo = double.NaN;   // % de um núcleo usado pela tarefa mais pesada do jogo
        public double Cpu = double.NaN;          // % do processador inteiro
        public double MemPct = double.NaN, MemGB = double.NaN; // memória confirmada × limite
        public double RamLivreGB = double.NaN;
        public double Paginas = double.NaN;      // leituras de memória no disco por segundo
        public double DiscoMs = double.NaN;      // demora de leitura do disco mais lento
        public double Watts = double.NaN, Temp = double.NaN, VramGB = double.NaN;
        public bool PorCalor, PorEnergia;        // placa NVIDIA segurando o clock
        public string OutroCpu, OutroMem;        // programa (fora o jogo) que mais usa processador / memória
        public double OutroCpuPct, OutroMemGB, JogoMemGB;
    }

    /// <summary>
    /// Lê os contadores do Windows (PDH), a lista de processos do sistema e a NVIDIA (NVML), sem abrir o processo do jogo.
    /// Tem que ser leve, porque roda junto com a partida: os contadores "Thread" do PDH custavam 350 ms por leitura.
    /// </summary>
    sealed class Sensores : IDisposable
    {
        readonly int jogo;
        readonly IntPtr consulta;
        readonly IntPtr cPlaca, cCpu, cPaginas, cDisco;
        IntPtr nv;

        Dictionary<int, long> cpuAntes = new Dictionary<int, long>(), tarefaAntes = new Dictionary<int, long>();
        long instanteAntes;
        int tamLista = 1 << 20;

        /// <param name="jogo">Número (PID) do processo do jogo.</param>
        public Sensores(int jogo)
        {
            this.jogo = jogo;
            if (PdhOpenQuery(null, IntPtr.Zero, out consulta) != 0) throw new Exception("os contadores de desempenho do Windows não abriram");
            cPlaca = Somar(@"\GPU Engine(*)\Utilization Percentage");
            cCpu = Somar(@"\Processor(*)\% Processor Time");
            cPaginas = Somar(@"\Memory\Page Reads/sec");
            cDisco = Somar(@"\PhysicalDisk(*)\Avg. Disk sec/Read");
            PdhCollectQueryData(consulta); // porcentagens precisam de duas leituras
            LerProcessos(new Amostra());
            try { if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out nv) != 0) nv = IntPtr.Zero; } catch { nv = IntPtr.Zero; }
        }

        IntPtr Somar(string caminho) => PdhAddEnglishCounter(consulta, caminho, IntPtr.Zero, out IntPtr h) == 0 ? h : IntPtr.Zero;

        public Amostra Ler()
        {
            var a = new Amostra();
            PdhCollectQueryData(consulta);

            // Placa: soma os programas em cada motor 3D e fica com o motor mais ocupado.
            var motores = new Dictionary<string, double>();
            foreach (var (nome, v) in Lista(cPlaca))
            {
                int i = nome.IndexOf("luid", StringComparison.Ordinal);
                if (i < 0 || nome.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string m = nome.Substring(i);
                motores.TryGetValue(m, out double s);
                motores[m] = s + v;
            }
            foreach (var m in motores.Values) if (double.IsNaN(a.Placa) || m > a.Placa) a.Placa = Math.Min(100, m);

            foreach (var (nome, v) in Lista(cCpu)) if (nome == "_Total") a.Cpu = v;
            foreach (var (_, v) in Lista(cPaginas)) a.Paginas = v;
            foreach (var (nome, v) in Lista(cDisco)) if (nome != "_Total" && (double.IsNaN(a.DiscoMs) || v * 1000 > a.DiscoMs)) a.DiscoMs = v * 1000;

            var pf = Native.Desempenho();
            const double GB = 1024.0 * 1024 * 1024;
            if (pf != null) { a.MemGB = pf.CommitTotal / GB; a.MemPct = pf.CommitTotal / pf.CommitLimit * 100; a.RamLivreGB = pf.PhysAvail / GB; }

            LerProcessos(a);

            if (nv != IntPtr.Zero)
                try
                {
                    if (nvmlDeviceGetUtilizationRates(nv, out var u) == 0) a.Placa = u.gpu;
                    if (nvmlDeviceGetPowerUsage(nv, out uint mw) == 0) a.Watts = mw / 1000.0;
                    if (nvmlDeviceGetTemperature(nv, 0, out uint t) == 0) a.Temp = t;
                    if (nvmlDeviceGetMemoryInfo(nv, out var mi) == 0) a.VramGB = mi.used / GB;
                    if (nvmlDeviceGetCurrentClocksThrottleReasons(nv, out ulong r) == 0)
                    {
                        a.PorEnergia = (r & 0x4) != 0;                 // limite de energia
                        a.PorCalor = (r & (0x20 | 0x40)) != 0;         // calor (software/hardware)
                    }
                }
                catch { }
            return a;
        }

        /// <summary>
        /// Uma única leitura da lista de processos do Windows (a mesma do Gerenciador de Tarefas) dá o processador e a memória
        /// de cada programa e o tempo de cada tarefa do jogo. Navegadores têm vários processos: soma pelo nome.
        /// </summary>
        void LerProcessos(Amostra a)
        {
            IntPtr p = Marshal.AllocHGlobal(tamLista);
            try
            {
                int r;
                while ((r = NtQuerySystemInformation(5, p, tamLista, out int precisa)) == unchecked((int)0xC0000004)) // lista maior que o espaço
                {
                    Marshal.FreeHGlobal(p); p = IntPtr.Zero;
                    tamLista = Math.Max(precisa, tamLista) + (1 << 18);
                    p = Marshal.AllocHGlobal(tamLista);
                }
                if (r != 0) return;

                long agora = System.Diagnostics.Stopwatch.GetTimestamp();
                double dt = (agora - instanteAntes) / (double)System.Diagnostics.Stopwatch.Frequency * 1e7; // em unidades de 100 ns
                var cpu = new Dictionary<int, long>(); var tarefas = new Dictionary<int, long>();
                var somaCpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); var somaMem = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                int eu = System.Diagnostics.Process.GetCurrentProcess().Id;

                for (IntPtr e = p; ;) // SYSTEM_PROCESS_INFORMATION (x64): 256 bytes + 80 por tarefa
                {
                    int prox = Marshal.ReadInt32(e), pid = (int)Marshal.ReadInt64(e, 80);
                    long t = Marshal.ReadInt64(e, 40) + Marshal.ReadInt64(e, 48), mem = Marshal.ReadInt64(e, 200);
                    cpu[pid] = t;
                    if (pid == jogo)
                    {
                        a.JogoMemGB = mem / 1073741824.0;
                        int n = Marshal.ReadInt32(e, 4);
                        for (int i = 0; i < n; i++)
                        {
                            IntPtr th = e + 256 + i * 80;
                            int tid = (int)Marshal.ReadInt64(th, 48);
                            long tt = Marshal.ReadInt64(th) + Marshal.ReadInt64(th, 8);
                            tarefas[tid] = tt;
                            if (instanteAntes != 0 && tarefaAntes.TryGetValue(tid, out long ta))
                            {
                                double pct = Math.Min(100, (tt - ta) / dt * 100);
                                if (double.IsNaN(a.ThreadJogo) || pct > a.ThreadJogo) a.ThreadJogo = pct;
                            }
                        }
                    }
                    else if (pid != 0 && pid != eu)
                    {
                        int tam = (ushort)Marshal.ReadInt16(e, 56);
                        string nome = tam == 0 ? "?" : Marshal.PtrToStringUni(Marshal.ReadIntPtr(e, 64), tam / 2);
                        if (nome.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) nome = nome.Substring(0, nome.Length - 4);
                        if (nome != "Memory Compression")
                        {
                            somaMem.TryGetValue(nome, out double m); somaMem[nome] = m + mem;
                            if (cpuAntes.TryGetValue(pid, out long ca) && t >= ca) { somaCpu.TryGetValue(nome, out double c); somaCpu[nome] = c + (t - ca); }
                        }
                    }
                    if (prox == 0) break;
                    e += prox;
                }

                foreach (var s in somaMem) if (s.Value / 1073741824.0 > a.OutroMemGB) { a.OutroMem = s.Key; a.OutroMemGB = s.Value / 1073741824.0; }
                if (instanteAntes != 0)
                    foreach (var s in somaCpu) { double pct = s.Value / dt / Environment.ProcessorCount * 100; if (pct > a.OutroCpuPct) { a.OutroCpu = s.Key; a.OutroCpuPct = pct; } }
                cpuAntes = cpu; tarefaAntes = tarefas; instanteAntes = agora;
            }
            finally { if (p != IntPtr.Zero) Marshal.FreeHGlobal(p); }
        }

        static List<(string nome, double v)> Lista(IntPtr contador)
        {
            var l = new List<(string, double)>();
            if (contador == IntPtr.Zero) return l;
            const uint Formato = 0x200 | 0x8000; // double, sem cortar em 100
            uint tam = 0;
            if (PdhGetFormattedCounterArray(contador, Formato, ref tam, out _, IntPtr.Zero) != 0x800007D2) return l;
            tam += 16384; // processos podem nascer entre as duas chamadas
            IntPtr p = Marshal.AllocHGlobal((int)tam);
            try
            {
                if (PdhGetFormattedCounterArray(contador, Formato, ref tam, out uint n, p) != 0) return l;
                for (int i = 0; i < n; i++)
                {
                    IntPtr it = p + i * 24; // nome @0, estado @8, valor @16 (x64)
                    uint estado = (uint)Marshal.ReadInt32(it, 8);
                    if (estado > 1) continue; // 0 = válido, 1 = valor novo
                    l.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(it)), BitConverter.Int64BitsToDouble(Marshal.ReadInt64(it, 16))));
                }
            }
            finally { Marshal.FreeHGlobal(p); }
            return l;
        }

        public void Dispose()
        {
            PdhCloseQuery(consulta);
            if (nv != IntPtr.Zero) { nv = IntPtr.Zero; try { nvmlShutdown(); } catch { } }
        }

        // As DLLs só podem vir do System32: o programa roda como administrador e costuma ficar na pasta Downloads.
        const DllImportSearchPath Sys = DllImportSearchPath.System32;
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW"), DefaultDllImportSearchPaths(Sys)] static extern uint PdhOpenQuery(string fonte, IntPtr u, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW"), DefaultDllImportSearchPaths(Sys)] static extern uint PdhAddEnglishCounter(IntPtr q, string caminho, IntPtr u, out IntPtr c);
        [DllImport("pdh.dll"), DefaultDllImportSearchPaths(Sys)] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW"), DefaultDllImportSearchPaths(Sys)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint formato, ref uint tam, out uint n, IntPtr itens);
        [DllImport("pdh.dll"), DefaultDllImportSearchPaths(Sys)] static extern uint PdhCloseQuery(IntPtr q);

        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int classe, IntPtr p, int tam, out int precisa);

        struct NvUso { public uint gpu, memoria; }
        struct NvMem { public ulong total, livre, used; }
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlInit_v2();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlShutdown();
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetUtilizationRates(IntPtr d, out NvUso u);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out NvMem m);
        [DllImport("nvml.dll"), DefaultDllImportSearchPaths(Sys)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr d, out ulong r);
    }
}
