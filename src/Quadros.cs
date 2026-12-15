using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace OtimizaPC
{
    /// <summary>
    /// Escuta os quadros que os jogos entregam ao Windows (eventos "Present" do DXGI/D3D9, pelo ETW).
    /// É a mesma fonte do PresentMon: só leitura, de fora do jogo; não abre nem injeta nada no processo dele.
    /// Precisa de administrador.
    /// </summary>
    sealed class Quadros : IDisposable
    {
        public struct Quadro { public long Qpc; public ulong Cadeia; }

        const string Sessao = "FPSDeElite-Quadros";
        static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        const ulong Invalido = ulong.MaxValue;
        const int MaxPorProcesso = 2000000; // ~2 h a 250 FPS

        readonly object trava = new object();
        readonly Dictionary<int, List<Quadro>> porPid = new Dictionary<int, List<Quadro>>();
        readonly Dictionary<int, long> contador = new Dictionary<int, long>();
        readonly Retorno retorno; // guardado em campo: o Windows chama esta função enquanto a sessão existir
        ulong sessao, leitura = Invalido;
        Thread linha;
        int guardarPid;

        public Quadros() { retorno = AoReceber; }

        public void Iniciar()
        {
            if (IntPtr.Size != 8) throw new Exception("o medidor só funciona no Windows de 64 bits");
            Parar(Sessao); // sobra de uma execução que fechou à força
            IntPtr p = Propriedades();
            try
            {
                int r = StartTrace(out sessao, Sessao, p);
                if (r == 5) throw new UnauthorizedAccessException("precisa de administrador para ler os quadros");
                if (r != 0) throw new Exception($"o Windows não deixou iniciar a leitura dos quadros (código {r})");
            }
            finally { Marshal.FreeHGlobal(p); }

            try
            {
                Guid g = Dxgi;
                int r = EnableTraceEx2(sessao, ref g, 1, 5, 0x8000000000000002UL, 0, 0, IntPtr.Zero);
                if (r != 0) throw new Exception($"o Windows não liberou os eventos de quadro (código {r})");
                g = D3d9;
                EnableTraceEx2(sessao, ref g, 1, 5, 0x8000000000000002UL, 0, 0, IntPtr.Zero); // jogos antigos; se falhar, segue

                IntPtr nome = Marshal.StringToHGlobalUni(Sessao), log = Zerado(448); // EVENT_TRACE_LOGFILEW (x64)
                try
                {
                    Marshal.WriteIntPtr(log, 8, nome);
                    Marshal.WriteInt32(log, 28, 0x100 | 0x1000 | 0x10000000); // tempo real | relógio QPC puro | EVENT_RECORD
                    Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(retorno));
                    leitura = OpenTrace(log);
                }
                finally { Marshal.FreeHGlobal(log); Marshal.FreeHGlobal(nome); }
                if (leitura == Invalido) throw new Exception("não consegui abrir a leitura dos quadros");
            }
            catch { Dispose(); throw; }

            linha = new Thread(() => { var h = new[] { leitura }; ProcessTrace(h, 1, IntPtr.Zero, IntPtr.Zero); }) { IsBackground = true, Name = "quadros" };
            linha.Start();
        }

        void AoReceber(IntPtr ev)
        {
            // EVENT_RECORD: pid @12, instante @16, provedor @24, id @40, dados @96 (tamanho @86)
            int id = (ushort)Marshal.ReadInt16(ev, 40);
            int g = Marshal.ReadInt32(ev, 24);
            bool dxgi = g == unchecked((int)0xCA11C036), d9 = g == 0x783ACA0A;
            if (!(dxgi && (id == 42 || id == 55)) && !(d9 && id == 1)) return;
            IntPtr dados = Marshal.ReadIntPtr(ev, 96);
            int tam = (ushort)Marshal.ReadInt16(ev, 86), ptr = (Marshal.ReadInt16(ev, 4) & 0x20) != 0 ? 4 : 8; // 0x20 = jogo de 32 bits
            if (dados == IntPtr.Zero || tam < ptr + 4) return;
            if (dxgi && (Marshal.ReadInt32(dados, ptr) & 1) != 0) return; // DXGI_PRESENT_TEST: não mostra nada na tela
            ulong cadeia = ptr == 8 ? (ulong)Marshal.ReadInt64(dados) : (uint)Marshal.ReadInt32(dados);
            int pid = Marshal.ReadInt32(ev, 12);
            long qpc = Marshal.ReadInt64(ev, 16);
            lock (trava)
            {
                contador.TryGetValue(pid, out long n);
                contador[pid] = n + 1;
                if (pid != guardarPid) return;
                if (!porPid.TryGetValue(pid, out var l)) porPid[pid] = l = new List<Quadro>(65536);
                if (l.Count < MaxPorProcesso) l.Add(new Quadro { Qpc = qpc, Cadeia = cadeia });
            }
        }

        /// <summary>Total de quadros entregues por este processo desde que a leitura começou.</summary>
        public long Contar(int pid) { lock (trava) return contador.TryGetValue(pid, out long n) ? n : 0; }

        /// <summary>Começa a guardar cada quadro deste processo (esquece os anteriores).</summary>
        public void Guardar(int pid) { lock (trava) { porPid.Clear(); guardarPid = pid; } }

        /// <summary>Quadros guardados, só da janela principal do jogo (a que mais entregou quadros), em ordem de tempo.</summary>
        public List<Quadro> Colher()
        {
            List<Quadro> l;
            lock (trava) { l = porPid.TryGetValue(guardarPid, out var x) ? new List<Quadro>(x) : new List<Quadro>(); porPid.Clear(); guardarPid = 0; }
            var votos = new Dictionary<ulong, int>();
            foreach (var q in l) { votos.TryGetValue(q.Cadeia, out int n); votos[q.Cadeia] = n + 1; }
            ulong melhor = 0; int max = 0;
            foreach (var v in votos) if (v.Value > max) { max = v.Value; melhor = v.Key; }
            l.RemoveAll(q => q.Cadeia != melhor);
            l.Sort((a, b) => a.Qpc.CompareTo(b.Qpc)); // cada núcleo tem seu buffer: a ordem de chegada não é garantida
            return l;
        }

        public void Dispose()
        {
            if (sessao != 0) { Parar(Sessao); sessao = 0; }
            if (leitura != Invalido) { CloseTrace(leitura); leitura = Invalido; }
            linha?.Join(3000);
            linha = null;
        }

        // ------------------------------------------------------------------ ETW
        static IntPtr Zerado(int n) { IntPtr p = Marshal.AllocHGlobal(n); Marshal.Copy(new byte[n], 0, p, n); return p; }

        static IntPtr Propriedades()
        {
            const int n = 120 + 512; // EVENT_TRACE_PROPERTIES (x64) + espaço para o nome
            IntPtr p = Zerado(n);
            Marshal.WriteInt32(p, 0, n);
            Marshal.WriteInt32(p, 40, 1);        // relógio QPC
            Marshal.WriteInt32(p, 44, 0x20000);  // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 64);       // buffer de 64 KB
            Marshal.WriteInt32(p, 56, 64);       // no máximo 64 buffers
            Marshal.WriteInt32(p, 64, 0x100);    // tempo real
            Marshal.WriteInt32(p, 68, 1);        // entrega a cada 1 s
            Marshal.WriteInt32(p, 116, 120);     // onde fica o nome
            return p;
        }

        static void Parar(string nome)
        {
            IntPtr p = Propriedades();
            try { ControlTrace(0, nome, p, 1); } finally { Marshal.FreeHGlobal(p); }
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void Retorno(IntPtr ev);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")] static extern int StartTrace(out ulong h, string nome, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern int ControlTrace(ulong h, string nome, IntPtr props, uint codigo);
        [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong h, ref Guid provedor, uint codigo, byte nivel, ulong algum, ulong todos, uint espera, IntPtr extra);
        [DllImport("advapi32.dll", EntryPoint = "OpenTraceW")] static extern ulong OpenTrace(IntPtr log);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] h, uint n, IntPtr ini, IntPtr fim);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong h);
    }
}
