using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OtimizaPC
{
    /// <summary>
    /// A folha (7 folíolos serrilhados) desenhada em código: a mesma geometria vira o ícone das janelas,
    /// o .ico do executável e o SVG do relatório.
    /// </summary>
    static class Folha
    {
        public static readonly Color Verde = Color.FromArgb(34, 197, 94), Lima = Color.FromArgb(163, 230, 53), Mata = Color.FromArgb(12, 38, 24);

        /// <summary>Contornos da folha num quadro 100×100 (base no centro de baixo).</summary>
        public static List<PointF[]> Contornos()
        {
            var l = new List<PointF[]>();
            // (ângulo a partir do "para cima", comprimento, largura relativa)
            var folios = new (double ang, double comp, double larg)[]
            {
                (0, 60, 0.115), (-30, 53, 0.115), (30, 53, 0.115), (-62, 42, 0.12), (62, 42, 0.12), (-100, 25, 0.13), (100, 25, 0.13),
            };
            var bx = 50f; var by = 72f;
            foreach (var (ang, comp, larg) in folios)
            {
                var pts = new List<PointF>();
                int n = 22;
                double w = comp * larg;
                // lado esquerdo da base à ponta, com dentes; depois o direito de volta
                for (int lado = 0; lado < 2; lado++)
                    for (int i = 0; i <= n; i++)
                    {
                        int k = lado == 0 ? i : n - i;
                        double t = (double)k / n;
                        double perfil = Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.7)), 1.1); // fino na base e na ponta
                        double dente = (k % 2 == 1 && t > 0.12 && t < 0.92) ? 1.22 : 1.0;
                        double x = (lado == 0 ? -1 : 1) * w * perfil * dente;
                        double y = -comp * t;
                        double a = ang * Math.PI / 180;
                        pts.Add(new PointF((float)(bx + x * Math.Cos(a) - y * Math.Sin(a)), (float)(by + x * Math.Sin(a) + y * Math.Cos(a))));
                    }
                l.Add(pts.ToArray());
            }
            // cabinho
            l.Add(new[] { new PointF(48.8f, 71), new PointF(51.2f, 71), new PointF(50.9f, 94), new PointF(49.1f, 94) });
            return l;
        }

        public static void Desenhar(Graphics g, RectangleF r, Color c1, Color c2)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var st = g.Save();
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width / 100f, r.Height / 100f);
            using (var br = new LinearGradientBrush(new PointF(0, 100), new PointF(0, 0), c1, c2))
                foreach (var p in Contornos()) g.FillPolygon(br, p);
            g.Restore(st);
        }

        /// <summary>Bitmap quadrado com a folha sobre um fundo arredondado escuro.</summary>
        public static Bitmap Imagem(int tam, bool fundo = true)
        {
            var b = new Bitmap(tam, tam, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                if (fundo)
                    using (var path = Arredondado(new RectangleF(0, 0, tam - 1, tam - 1), tam * 0.22f))
                    using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(tam, tam), Color.FromArgb(20, 60, 36), Mata))
                        g.FillPath(br, path);
                float m = fundo ? tam * 0.08f : 0;
                Desenhar(g, new RectangleF(m, m, tam - 2 * m, tam - 2 * m), Verde, Lima);
            }
            return b;
        }

        static GraphicsPath Arredondado(RectangleF r, float raio)
        {
            var p = new GraphicsPath();
            float d = raio * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Icon _icone;
        /// <summary>Ícone das janelas.</summary>
        public static Icon Icone => _icone ?? (_icone = Icon.FromHandle(Imagem(64).GetHicon()));

        /// <summary>A folha como SVG (para o relatório).</summary>
        public static string Svg(int tam, string id = "f")
        {
            var sb = new StringBuilder();
            sb.Append($"<svg width='{tam}' height='{tam}' viewBox='0 0 100 100' xmlns='http://www.w3.org/2000/svg'>");
            sb.Append($"<defs><linearGradient id='{id}' x1='0' y1='1' x2='0' y2='0'><stop offset='0' stop-color='#22c55e'/><stop offset='1' stop-color='#a3e635'/></linearGradient></defs>");
            foreach (var p in Contornos())
                sb.Append($"<polygon fill='url(#{id})' points='{string.Join(" ", p.Select(x => x.X.ToString("0.#", CultureInfo.InvariantCulture) + "," + x.Y.ToString("0.#", CultureInfo.InvariantCulture)))}'/>");
            sb.Append("</svg>");
            return sb.ToString();
        }

        /// <summary>Grava um .ico com 16/32/48/256 px (PNG dentro), para o executável.</summary>
        public static void GravarIco(string arq)
        {
            var tamanhos = new[] { 16, 24, 32, 48, 64, 128, 256 };
            var pngs = tamanhos.Select(t => { using (var b = Imagem(t)) using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }).ToList();
            using (var w = new BinaryWriter(File.Create(arq)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)tamanhos.Length);
                int ofs = 6 + 16 * tamanhos.Length;
                for (int i = 0; i < tamanhos.Length; i++)
                {
                    w.Write((byte)(tamanhos[i] >= 256 ? 0 : tamanhos[i])); w.Write((byte)(tamanhos[i] >= 256 ? 0 : tamanhos[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(ofs);
                    ofs += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
