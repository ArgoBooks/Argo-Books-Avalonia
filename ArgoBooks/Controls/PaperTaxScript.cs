using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Controls;

/// <summary>The tax arithmetic of InvoiceMath.TaxParts and TaxPartMath (docs/Calculations.md §4), run by the editable paper as the owner types.</summary>
public static class PaperTaxScript
{
    /// <summary>The key a part is listed under on the paper and in the script's results.</summary>
    public static string PartKey(RecordedTaxPart part) => TaxPartMath.KeyOf(part);

    public const string Source = """
window.__paperTax = (function() {
    // Money rounds half away from zero; the nudge keeps a half cent that floating point stores a hair low from rounding down.
    function round(v) {
        var s = v < 0 ? -1 : 1, c = Math.abs(v) * 100;
        return s * Math.round(c + Math.max(1e-9, c * 1e-12)) / 100;
    }
    function sum(a) { var t = 0; for (var i = 0; i < a.length; i++) t += a[i]; return t; }
    function charged(list) { var t = 0; list.forEach(function(p) { if (!p.rc) t += p.amount; }); return t; }
    function same(a, b) { return Math.abs(a - b) < 0.000001; }

    // A code that exempts the first part of each item's price, such as Massachusetts clothing, taxes only what is above it.
    function taxed(code, amount, item) {
        if (code.exempt === null || code.exempt === undefined || amount === 0 || !item) return amount;
        var untaxed = Math.abs(item.qty) * Math.min(Math.max(item.price, 0), code.exempt);
        return (amount < 0 ? -1 : 1) * Math.max(0, Math.abs(amount) - untaxed);
    }

    function parts(subtotals, lineCodes, discount, fee, shipping, codes, include, items) {
        var subtotal = sum(subtotals), order = [], amounts = {};
        for (var i = 0; i < subtotals.length; i++) {
            var id = lineCodes[i];
            if (!id || !codes[id]) continue;
            // With nothing priced, the fee and shipping still need somewhere to go, so the lines share them evenly.
            var share = subtotal > 0 ? subtotals[i] / subtotal : 1 / subtotals.length;
            var amount = taxed(codes[id], subtotals[i] + (fee + shipping - discount) * share, items && items[i]);
            if (!(id in amounts)) { amounts[id] = 0; order.push(id); }
            amounts[id] += amount;
        }

        var rows = [], groups = [], byKey = {};
        order.forEach(function(id, charge) {
            var code = codes[id], rc = !!code.rc;
            // A reverse-charge price never holds the tax, because the buyer owes it on top.
            var inside = !!include && !rc;
            var divisor = 100 + (inside ? code.percent : 0);
            code.parts.forEach(function(p) {
                var row = { charge: charge, inside: inside, key: p.key, tax: amounts[id] * p.percent / divisor };
                rows.push(row);
                if (!(p.key in byKey)) { byKey[p.key] = { key: p.key, rc: rc, label: p.label, total: 0, rows: [] }; groups.push(byKey[p.key]); }
                byKey[p.key].total += row.tax;
                byKey[p.key].rows.push(row);
            });
        });

        // A charge's tax inside its price is its share of each rounded part, so its taxable amount and its tax add up to the price.
        var net = order.map(function(id, charge) {
            var inside = 0;
            rows.forEach(function(r) {
                var total = byKey[r.key].total;
                if (r.charge === charge && r.inside && total !== 0) inside += round(total) * r.tax / total;
            });
            return amounts[id] - inside;
        });

        return groups.map(function(g) {
            var taxable = 0;
            g.rows.forEach(function(r) { taxable += net[r.charge]; });
            return { key: g.key, rc: g.rc, label: g.label, amount: round(g.total), taxable: round(taxable) };
        });
    }

    function shares(weights, total) {
        if (!weights.length) return [];
        var s = sum(weights);
        var out = weights.map(function(w) { return s === 0 ? 0 : round(total * w / s); });
        var largest = 0;
        for (var i = 1; i < weights.length; i++) if (Math.abs(weights[i]) > Math.abs(weights[largest])) largest = i;
        out[largest] = round(out[largest] + round(total) - sum(out));
        return out;
    }

    function scaleTo(list, total) {
        var amounts = shares(list.filter(function(p) { return !p.rc; }).map(function(p) { return p.amount; }), total);
        var next = 0;
        return list.map(function(p) { return p.rc ? p : { key: p.key, rc: p.rc, label: p.label, amount: amounts[next++], taxable: p.taxable }; });
    }

    function totals(data, subtotals, discount, discMode, fee, feeMode, shipping, deposit, liveKept, liveItems) {
        var subtotal = sum(subtotals);
        var disc = discMode === 'percent' ? subtotal * discount / 100 : discount;
        disc = Math.min(Math.max(0, disc), Math.max(0, subtotal));
        var feeAmt = Math.max(0, feeMode === 'percent' ? subtotal * fee / 100 : fee);
        var base = Math.max(0, subtotal - disc + feeAmt + shipping);

        // Only the rows the document saves are taxed, so the tax and its discount and fee shares come from those rows alone.
        var kept = liveKept || data.kept || [];
        var taxSubtotals = subtotals.filter(function(s, i) { return kept[i] !== false; });
        var taxLines = (data.lines || []).filter(function(l, i) { return kept[i] !== false; });
        var taxItems = (liveItems || []).filter(function(it, i) { return kept[i] !== false; });
        var taxSubtotal = sum(taxSubtotals);
        var taxDisc = discMode === 'percent' ? taxSubtotal * discount / 100 : discount;
        taxDisc = Math.min(Math.max(0, taxDisc), Math.max(0, taxSubtotal));
        var taxFee = Math.max(0, feeMode === 'percent' ? taxSubtotal * fee / 100 : fee);

        // A saved document keeps the parts it was saved with until something they were worked out from changes.
        var saved = data.saved, list, tax;
        var unchanged = saved && saved.subtotals.length === taxSubtotals.length
            && saved.subtotals.every(function(s, i) { return same(s, taxSubtotals[i]); })
            && same(saved.discount, taxDisc) && same(saved.fee, taxFee) && same(saved.shipping, shipping);
        if (saved && (data.unresolved || unchanged)) {
            list = saved.parts.map(function(p) { return { key: p.key, rc: p.rc, label: p.label, amount: p.amount, taxable: p.taxable }; });
            tax = saved.tax;
        } else {
            list = parts(taxSubtotals, taxLines, taxDisc, taxFee, shipping, data.codes, data.include, taxItems);
            tax = charged(list);
        }
        if (data.override !== null && data.override !== undefined) {
            list = scaleTo(list, data.override);
            tax = charged(list);
        }

        var total = round(Math.max(0, base + (data.include ? 0 : tax) + Math.max(0, deposit || 0)));
        return { parts: list, tax: round(tax), total: total };
    }

    return { round: round, parts: parts, scaleTo: scaleTo, totals: totals };
})();
""";
}
