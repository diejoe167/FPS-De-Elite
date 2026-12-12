using System;
using System.Linq;
using System.Net;
using System.Text;

namespace OtimizaPC
{
    /// <summary>Monta o relatório em HTML (arquivo único, sem internet).</summary>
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
            Impacto.Alto => "<span class='imp alto'>impacto ALTO</span>",
            Impacto.Medio => "<span class='imp medio'>impacto médio</span>",
            Impacto.Baixo => "<span class='imp baixo'>impacto baixo</span>",
            _ => "",
        };

        public static string Gerar(Contexto c)
        {
            var sb = new StringBuilder();
            var pendentes = c.Achados.Where(a => a.Nivel == Nivel.Problema || a.Nivel == Nivel.Atencao || (a.Nivel == Nivel.Info && a.Impacto != Impacto.Nenhum && a.ComoResolver != null))
                                     .OrderBy(a => a.Impacto).ThenBy(a => a.Nivel).ToList();
            int nProb = c.Achados.Count(a => a.Nivel == Nivel.Problema), nAten = c.Achados.Count(a => a.Nivel == Nivel.Atencao), nOk = c.Achados.Count(a => a.Nivel == Nivel.Ok);

            sb.Append(@"<!DOCTYPE html><html lang='pt-BR'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<title>Diagnóstico do PC — ").Append(E(Environment.MachineName)).Append(@"</title><style>
:root{--bg:#0f1115;--card:#171a21;--borda:#262b36;--txt:#e6e8ee;--sub:#9aa3b2;--prob:#ef5350;--aten:#ffb300;--ok:#43a047;--info:#5c8dd6}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--txt);font:15px/1.55 'Segoe UI',system-ui,sans-serif}
main{max-width:1000px;margin:0 auto;padding:28px 20px 60px}h1{font-size:26px;margin:0 0 4px}h2{font-size:19px;margin:34px 0 12px;padding-bottom:6px;border-bottom:1px solid var(--borda)}
.sub{color:var(--sub);font-size:13px}.placar{display:flex;gap:12px;margin:18px 0 6px;flex-wrap:wrap}.placar div{background:var(--card);border:1px solid var(--borda);border-radius:10px;padding:10px 16px;min-width:120px}
.placar b{font-size:24px;display:block}.p1 b{color:var(--prob)}.p2 b{color:var(--aten)}.p3 b{color:var(--ok)}
.card{background:var(--card);border:1px solid var(--borda);border-left:4px solid var(--info);border-radius:10px;padding:12px 16px;margin:10px 0}
.card.Problema{border-left-color:var(--prob)}.card.Atencao{border-left-color:var(--aten)}.card.Ok{border-left-color:var(--ok)}
.card h3{font-size:15.5px;margin:0;display:flex;gap:8px;align-items:center;flex-wrap:wrap}.card p{margin:6px 0 0;color:#c9ceda}
.como{margin-top:8px;padding:8px 10px;background:#11141a;border-radius:6px;font-size:14px}.como b{color:var(--ok)}
.selo{font-size:11px;font-weight:700;text-transform:uppercase;padding:2px 7px;border-radius:5px;color:#111}.prob{background:var(--prob)}.aten{background:var(--aten)}.ok{background:var(--ok)}.info{background:var(--info)}
.imp{font-size:12px;color:var(--sub);border:1px solid var(--borda);border-radius:5px;padding:1px 6px}.imp.alto{color:#ff8a80;border-color:#5a2a2a}.imp.medio{color:#ffd180;border-color:#5a4a2a}
table{width:100%;border-collapse:collapse;margin-top:8px;font-size:13.5px}td,th{text-align:left;padding:5px 8px;border-bottom:1px solid var(--borda);vertical-align:top}th{color:var(--sub);font-weight:600}
.fatos td:first-child{color:var(--sub);width:210px;white-space:nowrap}ol{padding-left:22px}ol li{margin:6px 0}.area{font-size:12px;color:var(--sub)}
footer{margin-top:40px;color:var(--sub);font-size:12.5px}
.medidores{display:grid;grid-template-columns:repeat(auto-fill,minmax(290px,1fr));gap:10px;margin-bottom:6px}
.med{background:var(--card);border:1px solid var(--borda);border-radius:10px;padding:10px 14px}.medtop{display:flex;justify-content:space-between;font-size:14px}
.medtop b{font-size:18px}.barra{height:9px;background:#0b0d11;border-radius:5px;margin:6px 0;overflow:hidden}.barra i{display:block;height:100%;border-radius:5px}
.medtxt{font-size:12.5px;color:var(--sub)}
h3.grupo{font-size:14.5px;margin:18px 0 0;color:#c9ceda}.comp td:first-child{width:42%}.comp tr.e2 td{background:#2a2312}
.igual{color:var(--ok);font-weight:600}.dif{color:var(--aten);font-weight:700}.na{color:var(--sub)}
.comp tr.nota td{font-size:12.5px;color:var(--sub);padding-left:18px}.comp tr.como2 td{font-size:12.5px;color:#d9c48a;background:#1d1a10;padding-left:18px}
</style></head><body><main>");

            sb.Append($"<h1>Diagnóstico do PC para jogos</h1><div class='sub'>{E(Environment.MachineName)} · {DateTime.Now:dd/MM/yyyy HH:mm} · OtimizaPC {Program.Versao} · só leitura: nada foi alterado</div>");
            sb.Append($"<div class='placar'><div class='p1'><b>{nProb}</b>problemas</div><div class='p2'><b>{nAten}</b>pontos de atenção</div><div class='p3'><b>{nOk}</b>itens OK</div></div>");

            if (c.Medidores.Count > 0)
            {
                sb.Append("<h2>Uso agora</h2><div class='medidores'>");
                foreach (var m in c.Medidores)
                {
                    string cor = m.Pct >= 90 ? "var(--prob)" : m.Pct >= 75 ? "var(--aten)" : "var(--ok)";
                    sb.Append($"<div class='med'><div class='medtop'><span>{E(m.Rotulo)}</span><b>{m.Pct:0}%</b></div>" +
                              $"<div class='barra'><i style='width:{m.Pct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}%;background:{cor}'></i></div>" +
                              $"<div class='medtxt'>{E(m.Texto)}</div></div>");
                }
                sb.Append("</div><div class='sub'>Foto do momento em que o programa rodou. Com o jogo aberto, os números mostram o quanto o jogo exige do PC.</div>");
            }

            sb.Append("<h2>O que mais vale a pena (em ordem de impacto)</h2>");
            if (pendentes.Count == 0) sb.Append("<p>Nada importante para mexer. O PC está bem configurado. 🎉</p>");
            else
            {
                sb.Append("<ol>");
                foreach (var a in pendentes) sb.Append($"<li>{Selo(a.Nivel)} {Imp(a.Impacto)} {E(a.Titulo)} <span class='area'>— {E(a.Area)}</span></li>");
                sb.Append("</ol>");
            }

            if (c.Comparacao.Count > 0)
            {
                int iguais = c.Comparacao.Count(l => l.Estado == 1), dif = c.Comparacao.Count(l => l.Estado == 2), infos = c.Comparacao.Count(l => l.Estado == 3);
                sb.Append($"<h2>Comparação com o PC do {E(c.RefNome)}</h2>");
                sb.Append($"<div class='sub'>Configurações do PC do {E(c.RefNome)} de {E(c.RefData)}. <b>{iguais}</b> iguais, <b>{dif}</b> diferentes, {infos} só informativos (decisão pessoal, não contam). " +
                          "Coisas que dependem do hardware (monitor, placa, memória) ficam nas seções de baixo. Diferente não quer dizer errado — mas é o que muda em relação ao PC de referência.</div>");
                foreach (var g in c.Comparacao.GroupBy(l => l.Grupo))
                {
                    sb.Append($"<h3 class='grupo'>{E(g.Key)}</h3><table class='comp'><tr><th>Configuração</th><th>Este PC</th><th>PC do {E(c.RefNome)}</th><th></th></tr>");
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
                    sb.Append("</table>");
                }
            }

            sb.Append("<h2>Resumo do PC</h2><table class='fatos'>");
            foreach (var f in c.Fatos) sb.Append($"<tr><td>{E(f.Key)}</td><td>{E(f.Value)}</td></tr>");
            sb.Append("</table>");

            foreach (var g in c.Achados.GroupBy(a => a.Area))
            {
                sb.Append($"<h2>{E(g.Key)}</h2>");
                foreach (var a in g.OrderBy(a => a.Nivel).ThenBy(a => a.Impacto))
                {
                    sb.Append($"<div class='card {a.Nivel}'><h3>{Selo(a.Nivel)} {E(a.Titulo)} {Imp(a.Impacto)}</h3>");
                    if (!string.IsNullOrEmpty(a.PorQue)) sb.Append($"<p>{E(a.PorQue)}</p>");
                    if (!string.IsNullOrEmpty(a.ComoResolver)) sb.Append($"<div class='como'><b>Como resolver:</b> {E(a.ComoResolver)}</div>");
                    if (a.Tabela != null && a.Tabela.Count > 0)
                    {
                        sb.Append("<table><tr>");
                        foreach (var h in a.Tabela[0]) sb.Append($"<th>{E(h)}</th>");
                        sb.Append("</tr>");
                        foreach (var row in a.Tabela.Skip(1))
                        {
                            sb.Append("<tr>");
                            foreach (var cel in row) sb.Append($"<td>{E(cel)}</td>");
                            sb.Append("</tr>");
                        }
                        sb.Append("</table>");
                    }
                    sb.Append("</div>");
                }
            }

            sb.Append("<footer>Este programa só LEU informações do Windows — nenhuma configuração foi alterada. Mande este arquivo para quem vai te ajudar a otimizar. " +
                      "O relatório mostra nome do computador, programas instalados e pastas dos jogos; não contém senhas nem arquivos pessoais.</footer></main></body></html>");
            return sb.ToString();
        }
    }
}
