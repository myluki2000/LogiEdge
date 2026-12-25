// Default ZUGFeRD invoice template (German), rendered client-side from the injected `data` JSON.
// SOURCE OF TRUTH: .notes/erechnung/default-invoice-template.html — this const is a generated
// copy (embedded as a raw string literal because the csproj must not be modified for an
// EmbeddedResource). If the .notes file changes, regenerate this file from it.

namespace LogiEdge.Service.Invoicing.Services;

public static class DefaultInvoiceTemplate
{
    public const string Html = """
<!-- Default ZUGFeRD invoice template (German). Rendered client-side from the injected `data` JSON:
     InvoicePrintModel { kind, number, issueDate, performanceDate, orderReference, currency, seller{...}, buyer{...},
       originalInvoiceNumber, precedingInvoiceIssueDate, correctionReason, notes,
       paymentTermsText, paymentMeansCode, iban, bic, lines[{position, description, detail, performanceDate, quantity, unitName,
       netUnitPrice, vatRate, vatCategoryCode, adjustments[{amount, percent, reason}]}],
       documentAdjustments[{amount, percent, reason}], vatCategories[{category, categoryCode, rate, exemptionReason, taxBasis, vat}],
       totals{lineTotal, allowanceTotal, chargeTotal, taxBasisTotal, taxTotal, grandTotal, prepaid, duePayable} } -->
<!DOCTYPE html>
<html lang="de">
<head>
<meta charset="utf-8" />
<style>
  @page { size: A4; margin: 15mm 12mm 18mm 12mm; }
  * { box-sizing: border-box; }
  body { font-family: "Segoe UI", Arial, sans-serif; font-size: 10pt; color: #1a1a1a; margin: 0; }
  .header { display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 18px; }
  .seller-block { max-width: 55%; font-size: 9pt; line-height: 1.45; }
  .seller-block .name { font-size: 12pt; font-weight: 600; margin-bottom: 2px; }
  .doc-title { text-align: right; }
  .doc-title h1 { font-size: 20pt; margin: 0 0 4px 0; font-weight: 700; }
  .doc-meta { text-align: right; font-size: 9pt; line-height: 1.5; white-space: nowrap; }
  .doc-meta b { display: inline-block; min-width: 88px; text-align: left; font-weight: 600; }
  table.lines { width: 100%; border-collapse: collapse; margin-top: 14px; }
  table.lines th { background: #2c3e50; color: #fff; font-size: 8.5pt; padding: 5px 6px; text-align: left; }
  table.lines td { border-bottom: 1px solid #d9d9d9; padding: 4px 6px; font-size: 9pt; vertical-align: top; }
  table.lines tr.adjustment-row td { background: #f5f6f7; font-size: 8.5pt; color: #444; border-bottom: 1px solid #e6e6e6; padding-left: 22px; }
  .num { text-align: right; white-space: nowrap; }
  .center { text-align: center; }
  .detail { color: #555; font-size: 8.5pt; white-space: pre-wrap; }
  .bottom { display: flex; justify-content: space-between; margin-top: 16px; gap: 24px; }
  .vat-block, .totals-block { min-width: 34%; }
  table.vat, table.totals { width: 100%; border-collapse: collapse; font-size: 9pt; }
  table.vat th, table.totals th { text-align: left; font-size: 8.5pt; color: #555; padding: 3px 6px; border-bottom: 1px solid #bbb; }
  table.vat td, table.totals td { padding: 3px 6px; border-bottom: 1px solid #e2e2e2; }
  table.vat tr.vat-reason td { font-size: 8pt; color: #666; }
  .num-cell { text-align: right; white-space: nowrap; }
  table.totals tr.grand td { font-weight: 700; font-size: 11pt; border-top: 2px solid #2c3e50; border-bottom: none; padding-top: 5px; }
  .payment-block { margin-top: 14px; font-size: 9pt; line-height: 1.5; background: #f5f6f7; padding: 8px 10px; border-radius: 4px; }
  .payment-block b { font-weight: 600; }
  .correction-block { margin-top: 10px; font-size: 9pt; line-height: 1.5; background: #f5f6f7; padding: 8px 10px; border-radius: 4px; }
  .correction-block b { font-weight: 600; }
  .notes { margin-top: 12px; font-size: 9pt; white-space: pre-wrap; color: #333; }
  .footer-note { margin-top: 14px; font-size: 7.5pt; color: #888; text-align: center; }
</style>
</head>
<body>
<div id="root"></div>
<script>
(function () {
  "use strict";

  function fmtMoney(value) {
    var sign = value < 0 ? "-" : "";
    return sign + Math.abs(value).toLocaleString("de-DE", { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + " \u20AC";
  }
  function fmtQty(value) {
    return value.toLocaleString("de-DE", { maximumFractionDigits: 4 });
  }
  // DateOnly serializes as "yyyy-MM-dd"; format manually (new Date() would shift the day in negative UTC offsets).
  function fmtDateOnly(value) {
    var p = String(value).split("-");
    return p[2] + "." + p[1] + "." + p[0];
  }
  function esc(value) {
    var div = document.createElement("div");
    div.textContent = value == null ? "" : String(value);
    return div.innerHTML;
  }

  var d = data || {};
  var isCreditNote = d.kind === "CreditNote";
  var isCorrection = d.kind === "Correction";
  var title = isCreditNote ? "GUTSCHRIFT" : (isCorrection ? "RECHNUNGS-KORREKTUR" : "RECHNUNG");

  var html = [];
  html.push('<div class="header">');
  html.push('<div class="seller-block"><div class="name">' + esc(d.seller.name) + "</div>");
  html.push(esc(d.seller.street) + (d.seller.houseNumber ? " " + esc(d.seller.houseNumber) : "") + "<br/>");
  html.push(esc(d.seller.zipCode) + " " + esc(d.seller.city) + "<br/>" + esc(d.seller.countryName || d.seller.countryCode));
  if (d.seller.vatId) html.push("<br/>USt-IdNr.: " + esc(d.seller.vatId));
  if (d.seller.taxNumber) html.push("<br/>Steuernummer: " + esc(d.seller.taxNumber));
  html.push("</div>");
  html.push('<div class="doc-title"><h1>' + title + "</h1><div class=\"doc-meta\">");
  if (d.number) html.push("<div><b>Nr.:</b> " + esc(d.number) + "</div>");
  if (d.issueDate) html.push("<div><b>Rechnungsdatum:</b> " + new Date(d.issueDate).toLocaleDateString("de-DE") + "</div>");
  // Null in a draft preview whose draft has no performance date yet.
  html.push("<div><b>Leistungsdatum:</b> " + (d.performanceDate ? fmtDateOnly(d.performanceDate) : "\u2013") + "</div>");
  if (d.orderReference) html.push("<div><b>Bestell-Nr.:</b> " + esc(d.orderReference) + "</div>");
  html.push("</div></div></div>");

  html.push('<div class="seller-block" style="margin-bottom:4px">');
  html.push("<b>Kunde</b><br/>" + esc(d.buyer.name) + "<br/>");
  html.push(esc(d.buyer.street) + (d.buyer.houseNumber ? " " + esc(d.buyer.houseNumber) : "") + "<br/>");
  html.push(esc(d.buyer.zipCode) + " " + esc(d.buyer.city) + "<br/>" + esc(d.buyer.countryName || d.buyer.countryCode));
  if (d.buyer.vatId) html.push("<br/>USt-IdNr.: " + esc(d.buyer.vatId));
  html.push("</div>");

  if (isCorrection) {
    var correctionParts = [];
    if (d.originalInvoiceNumber) correctionParts.push("<b>Original-Rechnungsnummer:</b> " + esc(d.originalInvoiceNumber));
    if (d.precedingInvoiceIssueDate) correctionParts.push("<b>Ausstellungsdatum der Originalrechnung:</b> " + fmtDateOnly(d.precedingInvoiceIssueDate));
    if (d.correctionReason) correctionParts.push("<b>Korrekturgrund:</b> " + esc(d.correctionReason));
    if (correctionParts.length > 0) html.push('<div class="correction-block">' + correctionParts.join("<br/>") + "</div>");
  }

  html.push('<table class="lines"><thead><tr>');
  html.push("<th style=\"width:30px\">Pos.</th><th class=\"center\" style=\"width:85px\">Leistungsdatum</th><th>Bezeichnung</th>");
  html.push('<th class="num" style="width:120px">Menge</th>');
  html.push('<th class="num" style="width:90px">Einzelpreis</th><th class="center" style="width:60px">USt-Satz</th>');
  html.push('<th class="num" style="width:100px">Gesamtpreis</th></tr></thead><tbody>');

  (d.lines || []).forEach(function (line) {
    html.push("<tr>");
    html.push("<td>" + line.position + "</td>");
    html.push('<td class="center">' + (line.performanceDate ? fmtDateOnly(line.performanceDate) : "") + "</td>");
    html.push("<td>" + esc(line.description));
    if (line.detail) html.push('<div class="detail">' + esc(line.detail) + "</div>");
    html.push("</td>");
    // The unit reads as a name next to the quantity (no separate column); the raw code is the
    // fallback so older injected data without `unitName` still renders something.
    var unit = line.unitName || line.unitCode || "";
    html.push('<td class="num">' + fmtQty(line.quantity) + (unit ? " " + esc(unit) : "") + "</td>");
    html.push('<td class="num">' + fmtMoney(line.netUnitPrice) + "</td>");
    var vatCategory = line.vatCategoryCode ? " (" + esc(line.vatCategoryCode) + ")" : "";
    html.push('<td class="center">' + line.vatRate.toLocaleString("de-DE", { maximumFractionDigits: 2 }) + " %" + vatCategory + "</td>");
    html.push('<td class="num" data-line-total="' + line.position + '"></td>');
    html.push("</tr>");
    (line.adjustments || []).forEach(function (adj) {
      var value = adj.percent != null ? fmtQty(Math.abs(adj.percent)) + " %" : fmtMoney(Math.abs(adj.amount));
      html.push('<tr class="adjustment-row"><td></td><td></td><td colspan="4">' + esc(adj.reason) + " (" + value + ")</td>");
      html.push('<td class="num">' + (adj.computedAmount != null ? fmtMoney(adj.computedAmount) : "") + "</td></tr>");
    });
  });
  html.push("</tbody></table>");

  if ((d.documentAdjustments || []).length > 0) {
    html.push('<div style="margin-top:10px;font-size:9pt">');
    d.documentAdjustments.forEach(function (adj) {
      var value = adj.percent != null ? fmtQty(Math.abs(adj.percent)) + " %" : fmtMoney(Math.abs(adj.amount));
      html.push("<div>" + esc(adj.reason) + " (" + value + ")</div>");
    });
    html.push("</div>");
  }

  html.push('<div class="bottom">');
  html.push('<div class="vat-block"><table class="vat"><thead><tr><th>USt-Satz</th><th class="num-cell">Steuerbasis</th><th class="num-cell">USt</th></tr></thead><tbody>');
  (d.vatCategories || []).forEach(function (cat) {
    html.push("<tr><td>" + cat.rate.toLocaleString("de-DE", { maximumFractionDigits: 2 }) + " % (" + esc(cat.categoryCode) + ")</td>");
    html.push('<td class="num-cell">' + fmtMoney(cat.taxBasis) + "</td>");
    html.push('<td class="num-cell">' + fmtMoney(cat.vat) + "</td></tr>");
    // BT-120 exemption reason for this category (E/AE/G/K); null for S/Z/O or when unset.
    if (cat.exemptionReason) html.push('<tr class="vat-reason"><td colspan="3">Befreiungsgrund: ' + esc(cat.exemptionReason) + "</td></tr>");
  });
  html.push("</tbody></table></div>");

  var t = d.totals || {};
  html.push('<div class="totals-block"><table class="totals">');
  html.push("<tr><th>Zwischensumme</th><td class=\"num-cell\">" + fmtMoney(t.lineTotal) + "</td></tr>");
  if (t.allowanceTotal !== 0) html.push("<tr><th>Rabatte gesamt</th><td class=\"num-cell\">" + fmtMoney(-Math.abs(t.allowanceTotal)) + "</td></tr>");
  if (t.chargeTotal !== 0) html.push("<tr><th>Zuschl\u00e4ge gesamt</th><td class=\"num-cell\">" + fmtMoney(t.chargeTotal) + "</td></tr>");
  html.push("<tr><th>Nettobetrag</th><td class=\"num-cell\">" + fmtMoney(t.taxBasisTotal) + "</td></tr>");
  html.push("<tr><th>USt gesamt</th><td class=\"num-cell\">" + fmtMoney(t.taxTotal) + "</td></tr>");
  html.push('<tr class="grand"><th>Gesamtbetrag</th><td class="num-cell">' + fmtMoney(t.grandTotal) + "</td></tr>");
  if (t.prepaid !== 0) html.push("<tr><th>Davon bereits geleistet</th><td class=\"num-cell\">" + fmtMoney(t.prepaid) + "</td></tr>");
  html.push('<tr class="grand"><th>F\u00e4llig zu zahlen</th><td class="num-cell">' + fmtMoney(t.duePayable) + "</td></tr>");
  html.push("</table></div></div>");

  var paymentParts = [];
  if (d.paymentTermsText) paymentParts.push("<b>Zahlungsbedingungen:</b> " + esc(d.paymentTermsText));
  if (d.dueDate) paymentParts.push("<b>F\u00e4llig am:</b> " + fmtDateOnly(d.dueDate));
  if (d.iban) paymentParts.push("<b>IBAN:</b> " + esc(d.iban));
  if (d.bic) paymentParts.push("<b>BIC:</b> " + esc(d.bic));
  if (paymentParts.length > 0) html.push('<div class="payment-block">' + paymentParts.join("<br/>") + "</div>");

  if (d.notes) html.push('<div class="notes">' + esc(d.notes) + "</div>");

  html.push('<div class="footer-note">ZUGFeRD-Faktura (Factur-X, Profil EXTENDED) \u2013 maschinell lesbarer Rechnungsinhalt ist dieser Datei eingebettet.</div>');

  document.getElementById("root").innerHTML = html.join("");

  // fill per-line totals from the precomputed model
  (d.lineTotals || []).forEach(function (lt) {
    var cell = document.querySelector('[data-line-total="' + lt.position + '"]');
    if (cell) cell.textContent = fmtMoney(lt.netAmount);
  });
})();
</script>
</body>
</html>
""";
}
