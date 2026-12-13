using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace OtimizaPC
{
    /// <summary>Monta o relatório em HTML (arquivo único, funciona sem internet).</summary>
    static class Relatorio
    {
        static string E(string s) => WebUtility.HtmlEncode(s ?? "");

        static string Selo(Nivel n) => n switch
        {
            Nivel.Problema => "<span class='selo prob'>Problema</span>",
            Nivel.Atencao => "<span class='selo aten'>Atenção</span>",
            Nivel.Ok => "<span class='selo ok'>OK</span>",
            _ => "<span class='selo info'>Info</span>",
        };

        static string Imp(Impacto i) => i switch
        {
            Impacto.Alto => "<span class='imp alto'>impacto alto</span>",
            Impacto.Medio => "<span class='imp medio'>impacto médio</span>",
            Impacto.Baixo => "<span class='imp baixo'>impacto baixo</span>",
            _ => "",
        };

        /// <summary>Id de âncora a partir do nome da seção.</summary>
        static string Id(string s)
        {
            var n = (s ?? "").Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder("s-");
            foreach (var ch in n)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
            }
            return sb.ToString();
        }

        const string Css = @"
:root{--bg:#090f0b;--bg2:#0d1510;--card:#121c16;--card2:#17241c;--borda:#22352a;--txt:#e9ecf3;--sub:#98a1b3;--fraco:#6c7486;
--prob:#ff5d5d;--aten:#ffb547;--ok:#3ccf8e;--info:#6aa8ff;--acc1:#22c55e;--acc2:#a3e635;--r:14px}
*{box-sizing:border-box}html{scroll-behavior:smooth;scroll-padding-top:16px}
body{margin:0;background:radial-gradient(1200px 600px at 10% -10%,#0f3a22 0%,transparent 60%),radial-gradient(900px 500px at 100% 0%,#24300c 0%,transparent 55%),var(--bg);
color:var(--txt);font:15px/1.6 'Segoe UI Variable Text','Segoe UI',system-ui,sans-serif;-webkit-font-smoothing:antialiased}
a{color:inherit}
.casca{display:grid;grid-template-columns:230px minmax(0,1fr);gap:28px;max-width:1240px;margin:0 auto;padding:28px 22px 70px}
nav.lado{position:sticky;top:20px;align-self:start;max-height:calc(100vh - 40px);overflow:auto;padding-right:4px}
nav.lado .marca{display:flex;align-items:center;gap:10px;font-weight:700;font-size:17px;margin:4px 0 18px}
.logo{width:30px;height:30px;border-radius:9px;background:#0f2a1a;border:1px solid #22c55e66;display:grid;place-items:center;box-shadow:0 4px 18px #22c55e40}
nav.lado a{display:flex;justify-content:space-between;gap:8px;text-decoration:none;color:var(--sub);font-size:13.5px;padding:6px 10px;border-radius:8px}
nav.lado a:hover{background:var(--card);color:var(--txt)}
nav.lado .tit{font-size:11px;text-transform:uppercase;letter-spacing:.08em;color:var(--fraco);margin:16px 10px 6px}
.cont{font-size:11px;font-weight:700;border-radius:20px;padding:0 7px;line-height:18px;height:18px}
.cont.prob{background:#ff5d5d26;color:var(--prob)}.cont.aten{background:#ffb54726;color:var(--aten)}.cont.ok{background:#3ccf8e1f;color:var(--ok)}
main{min-width:0}
.hero{position:relative;overflow:hidden;border-radius:20px;padding:26px 28px;background:linear-gradient(135deg,#10301e 0%,#11241a 55%,#16280e 100%);border:1px solid #1f4a2e}
.hero:after{content:'';position:absolute;right:-80px;top:-80px;width:280px;height:280px;border-radius:50%;background:radial-gradient(circle,#22c55e40,transparent 70%)}
.hero h1{margin:0;font-size:28px;letter-spacing:-.01em}.hero .sub{color:#b7bfd3;font-size:13.5px;margin-top:4px}
.pilula{display:inline-flex;align-items:center;gap:6px;font-size:12px;color:#e3f5c4;background:#a3e6351a;border:1px solid #a3e63540;border-radius:20px;padding:3px 10px;margin-top:12px}
.placar{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:12px;margin-top:20px;position:relative;z-index:1}
.placar div{background:#090f0ba6;border:1px solid var(--borda);border-radius:var(--r);padding:12px 16px}
.placar b{font-size:30px;display:block;line-height:1.1;font-variant-numeric:tabular-nums}.placar span{color:var(--sub);font-size:13px}
.p1 b{color:var(--prob)}.p2 b{color:var(--aten)}.p3 b{color:var(--ok)}
h2{font-size:19px;margin:38px 0 14px;display:flex;align-items:center;gap:10px;letter-spacing:-.01em}
h2 .n{font-size:12px;color:var(--sub);font-weight:500}
.sub{color:var(--sub);font-size:13px}
.prioridades{list-style:none;padding:0;margin:0;display:grid;gap:8px;counter-reset:p}
.prioridades li{counter-increment:p;display:flex;gap:12px;align-items:center;background:var(--card);border:1px solid var(--borda);border-radius:12px;padding:10px 14px}
.prioridades li:before{content:counter(p);flex:none;width:26px;height:26px;border-radius:8px;display:grid;place-items:center;font-weight:700;font-size:13px;background:var(--card2);color:var(--sub)}
.prioridades li.Problema:before{background:#ff5d5d22;color:var(--prob)}.prioridades li.Atencao:before{background:#ffb54722;color:var(--aten)}
.prioridades .t{flex:1;min-width:0}.prioridades a{text-decoration:none}.prioridades a:hover{text-decoration:underline}
.area{font-size:12px;color:var(--fraco)}
.card{background:var(--card);border:1px solid var(--borda);border-radius:var(--r);padding:14px 18px;margin:10px 0;position:relative}
.card:before{content:'';position:absolute;left:0;top:14px;bottom:14px;width:3px;border-radius:3px;background:var(--info)}
.card.Problema:before{background:var(--prob)}.card.Atencao:before{background:var(--aten)}.card.Ok:before{background:var(--ok)}
.card h3{font-size:15.5px;margin:0;display:flex;gap:8px;align-items:center;flex-wrap:wrap;font-weight:600}
.card p{margin:8px 0 0;color:#c6ccd9}
.como{margin-top:10px;padding:10px 12px;background:#0f2a22;border:1px solid #1f4a3b;border-radius:10px;font-size:14px;color:#d5f5e7}.como b{color:var(--ok)}
.selo{font-size:10.5px;font-weight:800;text-transform:uppercase;letter-spacing:.05em;padding:3px 8px;border-radius:6px}
.selo.prob{background:#ff5d5d22;color:var(--prob)}.selo.aten{background:#ffb54722;color:var(--aten)}.selo.ok{background:#3ccf8e1f;color:var(--ok)}.selo.info{background:#6aa8ff1f;color:var(--info)}
.imp{font-size:11.5px;color:var(--sub);border:1px solid var(--borda);border-radius:6px;padding:1px 7px}.imp.alto{color:#ff9b9b;border-color:#5a2a33}.imp.medio{color:#ffd08a;border-color:#5a4529}
.tab{overflow-x:auto;margin-top:10px;border:1px solid var(--borda);border-radius:10px}
table{width:100%;border-collapse:collapse;font-size:13.5px}td,th{text-align:left;padding:7px 10px;border-bottom:1px solid var(--borda);vertical-align:top}
tr:last-child td{border-bottom:0}th{color:var(--sub);font-weight:600;background:var(--bg2);font-size:12.5px}tbody tr:hover td{background:#ffffff05}
.fatos{display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:10px}
.fato{background:var(--card);border:1px solid var(--borda);border-radius:12px;padding:10px 14px}.fato div{font-size:12px;color:var(--sub)}.fato b{font-weight:600;font-size:14px;word-break:break-word}
.medidores{display:grid;grid-template-columns:repeat(auto-fill,minmax(280px,1fr));gap:10px;margin-bottom:8px}
.med{background:var(--card);border:1px solid var(--borda);border-radius:var(--r);padding:12px 16px}.medtop{display:flex;justify-content:space-between;align-items:baseline;font-size:14px}
.medtop b{font-size:20px;font-variant-numeric:tabular-nums}.barra{height:8px;background:#090f0b;border-radius:6px;margin:8px 0;overflow:hidden}.barra i{display:block;height:100%;border-radius:6px}
.medtxt{font-size:12.5px;color:var(--sub)}
.compinfo{display:flex;gap:10px;flex-wrap:wrap;margin:4px 0 6px}.chip{font-size:12.5px;border-radius:20px;padding:3px 11px;border:1px solid var(--borda);background:var(--card)}
.chip.igual{color:var(--ok);border-color:#1f4a3b}.chip.dif{color:var(--aten);border-color:#5a4529}
h3.grupo{font-size:13px;text-transform:uppercase;letter-spacing:.06em;color:var(--sub);margin:22px 0 0;font-weight:600}
.comp{table-layout:fixed}.comp th:nth-child(1){width:40%}.comp th:nth-child(2),.comp th:nth-child(3){width:23%}.comp tr.e2 td{background:#ffb5470d}
.igual{color:var(--ok);font-weight:600}.dif{color:var(--aten);font-weight:700}.na{color:var(--fraco)}
.comp tr.nota td{font-size:12.5px;color:var(--sub);padding-left:22px}.comp tr.como2 td{font-size:12.5px;color:#ffd99c;background:#ffb54712;padding-left:22px}
details.oks{margin-top:10px}details.oks summary{cursor:pointer;color:var(--sub);font-size:13.5px;padding:8px 12px;border:1px dashed var(--borda);border-radius:10px;list-style:none}
details.oks summary::-webkit-details-marker{display:none}details.oks summary:before{content:'▸ ';color:var(--ok)}details.oks[open] summary:before{content:'▾ '}
details.oks summary:hover{color:var(--txt)}
.ajustes{margin-top:30px;border-radius:var(--r);padding:16px 20px;background:linear-gradient(135deg,#22c55e1f,#a3e63514);border:1px solid #2f6b3f}
.ajustes b{color:#bbf7d0}
footer{margin-top:40px;color:var(--fraco);font-size:12.5px;border-top:1px solid var(--borda);padding-top:16px}
@media (max-width:900px){.casca{grid-template-columns:1fr}nav.lado{display:none}.placar{grid-template-columns:1fr}}
@media print{body{background:#fff;color:#111}nav.lado{display:none}.casca{display:block}.card,.med,.fato,.prioridades li{break-inside:avoid}}
.hero{position:relative;overflow:hidden}.hero>*{position:relative}.hero>.dagua{position:absolute;right:-30px;top:-40px;opacity:.09;transform:rotate(14deg);pointer-events:none}
";

        public static string Gerar(Contexto c)
        {
            var sb = new StringBuilder();
            var pendentes = c.Achados.Where(a => a.Nivel == Nivel.Problema || a.Nivel == Nivel.Atencao || (a.Nivel == Nivel.Info && a.Impacto != Impacto.Nenhum && a.ComoResolver != null))
                                     .OrderBy(a => a.Impacto).ThenBy(a => a.Nivel).ToList();
            int nProb = c.Achados.Count(a => a.Nivel == Nivel.Problema), nAten = c.Achados.Count(a => a.Nivel == Nivel.Atencao), nOk = c.Achados.Count(a => a.Nivel == Nivel.Ok);
            var areas = c.Achados.GroupBy(a => a.Area).ToList();

            sb.Append("<!DOCTYPE html><html lang='pt-BR'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>");
            sb.Append($"<title>Diagnóstico do PC — {E(Environment.MachineName)}</title><style>{Css}</style></head><body><div class='casca'>");

            // ---------- menu lateral
            sb.Append($"<nav class='lado'><div class='marca'><div class='logo'>{Folha.Svg(22, "fl")}</div>{E(Program.Nome)}</div>");
            sb.Append("<a href='#topo'>Resumo</a>");
            if (c.Medidores.Count > 0) sb.Append("<a href='#uso'>Uso agora</a>");
            sb.Append($"<a href='#prioridades'>Prioridades {(pendentes.Count > 0 ? $"<span class='cont aten'>{pendentes.Count}</span>" : "")}</a>");
            if (c.Comparacao.Count > 0)
            {
                int d = c.Comparacao.Count(l => l.Estado == 2);
                sb.Append($"<a href='#comparacao'>PC modelo {(d > 0 ? $"<span class='cont aten'>{d}</span>" : "<span class='cont ok'>✔</span>")}</a>");
            }
            sb.Append("<a href='#pc'>Resumo do PC</a><div class='tit'>Seções</div>");
            foreach (var g in areas.Where(x => !(x.Key == "Uso agora" && c.Medidores.Count > 0)))
            {
                int p = g.Count(a => a.Nivel == Nivel.Problema), at = g.Count(a => a.Nivel == Nivel.Atencao);
                string cont = p > 0 ? $"<span class='cont prob'>{p}</span>" : at > 0 ? $"<span class='cont aten'>{at}</span>" : "<span class='cont ok'>✔</span>";
                sb.Append($"<a href='#{Id(g.Key)}'>{E(g.Key)} {cont}</a>");
            }
            sb.Append("</nav><main>");

            // ---------- topo
            sb.Append($"<section class='hero' id='topo'><div class='dagua'>{Folha.Svg(260, "fd")}</div><h1>Diagnóstico do PC para jogos</h1>");
            sb.Append($"<div class='sub'>{E(Environment.MachineName)} · {DateTime.Now:dd/MM/yyyy HH:mm} · {E(Program.Nome)} {Program.Versao} · por {E(Program.Criador)}</div>");
            sb.Append("<div class='pilula'>🔒 Só leitura: nada foi alterado no PC</div>");
            sb.Append($"<div class='placar'><div class='p1'><b>{nProb}</b><span>problemas</span></div><div class='p2'><b>{nAten}</b><span>pontos de atenção</span></div><div class='p3'><b>{nOk}</b><span>itens OK</span></div></div></section>");

            // ---------- uso agora
            if (c.Medidores.Count > 0)
            {
                sb.Append("<h2 id='uso'>Uso agora</h2><div class='medidores'>");
                foreach (var m in c.Medidores)
                {
                    string cor = m.Pct >= 90 ? "var(--prob)" : m.Pct >= 75 ? "var(--aten)" : "linear-gradient(90deg,var(--acc1),var(--acc2))";
                    sb.Append($"<div class='med'><div class='medtop'><span>{E(m.Rotulo)}</span><b>{m.Pct:0}%</b></div>" +
                              $"<div class='barra'><i style='width:{m.Pct.ToString("0.#", CultureInfo.InvariantCulture)}%;background:{cor}'></i></div>" +
                              $"<div class='medtxt'>{E(m.Texto)}</div></div>");
                }
                sb.Append("</div><div class='sub'>Foto do momento em que o programa rodou. Com o jogo aberto, os números mostram o quanto o jogo exige do PC.</div>");
            }

            // ---------- prioridades
            sb.Append($"<h2 id='prioridades'>O que mais vale a pena <span class='n'>em ordem de impacto</span></h2>");
            if (pendentes.Count == 0) sb.Append("<div class='card Ok'><h3>Nada importante para mexer. O PC está bem configurado. 🎉</h3></div>");
            else
            {
                sb.Append("<ol class='prioridades'>");
                foreach (var a in pendentes)
                    sb.Append($"<li class='{a.Nivel}'><div class='t'>{Selo(a.Nivel)} {Imp(a.Impacto)} <a href='#{Id(a.Area)}'>{E(a.Titulo)}</a> <span class='area'>· {E(a.Area)}</span></div></li>");
                sb.Append("</ol>");
            }
            sb.Append("<div class='ajustes'>⚙️ <b>Quer que o programa arrume sozinho?</b> Na tela inicial do programa, clique em <b>Ajustes recomendados</b> e escolha o que mudar. Antes de jogar, use o <b>Modo Games</b>. " +
                      "Antes de mexer ele cria um ponto de restauração e guarda como estava cada item, e o botão “Desfazer tudo” volta exatamente ao que era.</div>");

            // ---------- comparação
            if (c.Comparacao.Count > 0)
            {
                int iguais = c.Comparacao.Count(l => l.Estado == 1), dif = c.Comparacao.Count(l => l.Estado == 2), infos = c.Comparacao.Count(l => l.Estado == 3);
                sb.Append($"<h2 id='comparacao'>Comparação com o PC modelo</h2>");
                sb.Append($"<div class='compinfo'><span class='chip igual'>✔ {iguais} iguais</span><span class='chip dif'>≠ {dif} diferentes</span><span class='chip'>ℹ {infos} informativos</span></div>");
                sb.Append($"<div class='sub'>Configurações do PC modelo, de {E(c.RefData)}. Coisas que dependem do hardware (monitor, placa, memória) ficam nas seções de baixo. " +
                          "Diferente não quer dizer errado: é o que muda em relação ao PC modelo. Os informativos são decisão pessoal e não contam.</div>");
                foreach (var g in c.Comparacao.GroupBy(l => l.Grupo))
                {
                    sb.Append($"<h3 class='grupo'>{E(g.Key)}</h3><div class='tab'><table class='comp'><thead><tr><th>Configuração</th><th>Este PC</th><th>PC modelo</th><th></th></tr></thead><tbody>");
                    foreach (var l in g)
                    {
                        string sinal = l.Estado == 1 ? "<span class='igual'>✔ igual</span>" : l.Estado == 2 ? "<span class='dif'>≠ diferente</span>"
                            : l.Estado == 3 ? "<span class='na'>ℹ informativo</span>" : "<span class='na'>— não existe nesse Windows</span>";
                        sb.Append($"<tr class='e{l.Estado}'><td>{E(l.Rotulo)}</td><td>{E(l.Aqui)}</td><td>{E(l.Referencia)}</td><td>{sinal}</td></tr>");
                        if (l.Estado == 3 && !string.IsNullOrEmpty(l.Nota))
                            sb.Append($"<tr class='nota'><td colspan='4'>{E(l.Nota)}</td></tr>");
                        if (l.Estado == 2 && !string.IsNullOrEmpty(l.Como))
                            sb.Append($"<tr class='como2'><td colspan='4'>Como mudar: {E(l.Como)}</td></tr>");
                    }
                    sb.Append("</tbody></table></div>");
                }
            }

            // ---------- resumo do PC
            sb.Append("<h2 id='pc'>Resumo do PC</h2><div class='fatos'>");
            foreach (var f in c.Fatos) sb.Append($"<div class='fato'><div>{E(f.Key)}</div><b>{E(f.Value)}</b></div>");
            sb.Append("</div>");

            // ---------- seções (os itens OK ficam recolhidos)
            foreach (var g in areas)
            {
                int p = g.Count(a => a.Nivel == Nivel.Problema), at = g.Count(a => a.Nivel == Nivel.Atencao);
                string n = p + at > 0 ? $"{p + at} para ver" : "tudo certo";
                sb.Append($"<h2 id='{Id(g.Key)}'>{E(g.Key)} <span class='n'>{n}</span></h2>");
                var ordem = g.OrderBy(a => a.Nivel).ThenBy(a => a.Impacto).ToList();
                var oks = ordem.Where(a => a.Nivel == Nivel.Ok && a.Tabela == null && a.PorQue == null).ToList();
                foreach (var a in ordem.Except(oks)) Card(sb, a);
                if (oks.Count > 0)
                {
                    sb.Append($"<details class='oks'><summary>{oks.Count} item(ns) OK nesta seção</summary>");
                    foreach (var a in oks) Card(sb, a);
                    sb.Append("</details>");
                }
            }

            sb.Append("<footer>Este programa só LEU informações do Windows; nenhuma configuração foi alterada. Mande este arquivo para quem vai te ajudar a otimizar. " +
                      "O relatório mostra nome do computador, programas instalados e pastas dos jogos; não contém senhas nem arquivos pessoais. " +
                      $"{E(Program.Nome)}, por {E(Program.Criador)}: código aberto (licença MIT).</footer></main></div></body></html>");
            return sb.ToString();
        }

        static void Card(StringBuilder sb, Achado a)
        {
            sb.Append($"<div class='card {a.Nivel}'><h3>{Selo(a.Nivel)} {E(a.Titulo)} {Imp(a.Impacto)}</h3>");
            if (!string.IsNullOrEmpty(a.PorQue)) sb.Append($"<p>{E(a.PorQue)}</p>");
            if (!string.IsNullOrEmpty(a.ComoResolver)) sb.Append($"<div class='como'><b>Como resolver:</b> {E(a.ComoResolver)}</div>");
            if (a.Tabela != null && a.Tabela.Count > 0)
            {
                sb.Append("<div class='tab'><table><thead><tr>");
                foreach (var h in a.Tabela[0]) sb.Append($"<th>{E(h)}</th>");
                sb.Append("</tr></thead><tbody>");
                foreach (var row in a.Tabela.Skip(1))
                {
                    sb.Append("<tr>");
                    foreach (var cel in row) sb.Append($"<td>{E(cel)}</td>");
                    sb.Append("</tr>");
                }
                sb.Append("</tbody></table></div>");
            }
            sb.Append("</div>");
        }
    }
}
