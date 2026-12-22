namespace IntuiMetra.Agent.RP9;

/// <summary>
/// Documents that move stock besides receipts, and RP9's own on hand. Rules checked against
/// INVN_SBS_QTY on 2026-12-22:
///   VOUCHER     VOU_TYPE 0 receipt, 1 return to vendor (takes stock out); VOU_CLASS 0 received, others
///               haven't moved stock (1 pending, 2 ASN, see Asns). SLIP_FLAG 1 is a received transfer: its slip moves
///               the stock, not the voucher too. Retail Pro's importer of RP8 data leaves the flag null,
///               so where there is no vendor code the agent sets it (Jeff, D85). RP9 itself isn't changed
///               STATUS 64 cancelled. A reversal is a voucher of the opposite type, so the type gives the
///               sign (RP9's Report_Modifier, view VOUCHER_V)
///   SLIP        takes stock from OUT_STORE_NO at once; it reaches IN_STORE_NO when its voucher (VOU_SID)
///               is received. PROC_STATUS 16 reversed, 32 reversing: both sides the other way round
///   ADJUSTMENT  ADJ_TYPE 0 quantity: moves ADJ_VALUE - ORIG_VALUE. Not ADJ_QTY, which an unfinished count
///               fills in too. 1 price and 2 cost move no stock (D34) and belong to no store, so they
///               aren't loaded yet
/// </summary>
internal sealed partial class Rp9Extract
{
    /// <summary>
    /// Advance shipping notices. An ASN is a voucher of class 2: receiving it turns the same record into an
    /// ordinary voucher with a new number, and its own number goes to ASN_NO (Jeff, D86). The loader keeps the
    /// ASN and closes it then. Open ones are read in full each run, so the loader can also tell which are gone.
    /// </summary>
    private void Asns()
    {
        const string scope = "h.vou_class = 2 AND NVL(h.held, 0) = 0 AND BITAND(NVL(h.status, 0), 64) = 0";
        using var lines = new Children(source.Read($"""
            SELECT TO_CHAR(l.vou_sid) parent, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, {Company("h.sbs_no")} company, h.store_no site_key,
                   NVL(l.orig_qty, l.qty) ordered_qty, l.price / {PriceTax} price, l.price * {PriceTaxWt} price_wt, NVL(l.cost, 0) cost
            FROM vou_item l JOIN voucher h ON h.vou_sid = l.vou_sid WHERE h.sbs_no IN ({_sbs}) AND {scope} ORDER BY h.created_date, h.vou_sid, l.item_pos
            """));
        foreach (var row in source.Read($"""
            SELECT {Company("h.sbs_no")} company, TO_CHAR(h.vou_sid) key, 'ASN' document_type, TO_CHAR(h.vou_no) document_no, h.store_no site_key, h.vend_code vendor_key,
                   COALESCE(h.clerk_id, h.createdby_id) employee_key, h.created_date occurred, h.po_ship_date ship_date, h.slip_eta_date expected_date, 1 is_active,
                   CASE WHEN h.po_no IS NOT NULL THEN 'PO' WHEN h.to_no IS NOT NULL THEN 'TO' END ref_doc_type, COALESCE(h.po_no, h.to_no) ref_doc_no,
                   h.pkg_no package_no, CASE WHEN {ReceivedTransfer("h")} THEN 1 ELSE 0 END slip_flag, h.note notes, CAST(h.modified_date AS DATE) source_modified
            FROM voucher h WHERE h.sbs_no IN ({_sbs}) AND {scope} ORDER BY h.created_date, h.vou_sid
            """))
        {
            var items = lines.Of((string)row["key"]!);
            foreach (var line in items)
            {
                line["fulfilled_qty"] = 0;
                line["allocations"] = new[] { new Dictionary<string, object?> { ["company"] = line["company"], ["site_key"] = line["site_key"], ["ordered_qty"] = line["ordered_qty"], ["fulfilled_qty"] = 0 } };
                line.Remove("company");
                line.Remove("site_key");
            }
            row["lines"] = items;
            Emit("order_document", row);
        }
        lines.End();
    }

    private static string ReceivedTransfer(string v) => $"(TRIM({v}.vend_code) IS NULL OR NVL({v}.slip_flag, 0) = 1)";

    private void Vouchers()
    {
        const string wanted = "NVL(h.held, 0) = 0 AND BITAND(NVL(h.status, 0), 64) = 0 AND h.vou_class = 0 AND h.vou_type IN (0, 1)";
        // A voucher is read again when its slip changes: a slip that reaches head office later takes over the stock (D85).
        var scope = $"h.sbs_no IN ({_sbs}) AND {InHistory} AND ({Changed("h")} OR EXISTS (SELECT 1 FROM slip x WHERE x.vou_sid = h.vou_sid AND {Changed("x")}))";
        foreach (var row in source.Read($"""
            SELECT CASE WHEN h.held = 1 THEN 'held' WHEN BITAND(NVL(h.status, 0), 64) <> 0 THEN 'cancelled' WHEN h.vou_class = 1 THEN 'pending' ELSE 'class ' || h.vou_class || ', type ' || h.vou_type END kind, COUNT(*) n
            FROM voucher h WHERE {scope} AND NOT ({wanted}) AND h.vou_class <> 2
            GROUP BY CASE WHEN h.held = 1 THEN 'held' WHEN BITAND(NVL(h.status, 0), 64) <> 0 THEN 'cancelled' WHEN h.vou_class = 1 THEN 'pending' ELSE 'class ' || h.vou_class || ', type ' || h.vou_type END ORDER BY 1
            """, Since))
            writer.Note("INFO", "NOT_RECEIVED", "receipt_document", null, $"{row["n"]} vouchers not loaded: {row["kind"]}.");

        // The slip that says it was received by this voucher, if it is one we load.
        const string slip = "SELECT MIN(TO_CHAR(s.slip_sid)) FROM slip s WHERE s.vou_sid = h.vou_sid AND NVL(s.held, 0) = 0 AND BITAND(NVL(s.status, 0), 64) = 0 AND s.slip_type = 0";
        const string sign = "CASE WHEN h.vou_type = 1 THEN -1 ELSE 1 END";
        using var lines = new Children(source.Read($"""
            SELECT TO_CHAR(l.vou_sid) parent, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, {sign} * l.qty line_qty, l.qty doc_line_qty,
                   NVL(l.cost, 0) cost, l.orig_cost, l.fc_cost, l.price / {PriceTax} price, l.price * {PriceTaxWt} price_wt, l.carton_no
            FROM vou_item l JOIN voucher h ON h.vou_sid = l.vou_sid WHERE {scope} AND {wanted} ORDER BY h.created_date, h.vou_sid, l.item_pos
            """, Since));
        var flagged = 0;
        var unlinked = 0;
        object? firstUnlinked = null;
        foreach (var row in source.Read($"""
            SELECT {Company("h.sbs_no")} company, TO_CHAR(h.vou_sid) key, CASE h.vou_type WHEN 1 THEN 'VENDOR_RETURN' ELSE 'RECEIPT' END document_type,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 16) <> 0 THEN 'REVERSED' ELSE 'POSTED' END status,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 32) <> 0 THEN TO_CHAR(h.ref_vou_sid) END reverses_key,
                   TO_CHAR(h.vou_no) document_no, h.store_no site_key, h.vend_code vendor_key, h.vend_invc_id vendor_invoice_no, h.po_no, h.to_no transfer_order_no, TO_CHAR(h.asn_no) asn_no,
                   CASE WHEN {ReceivedTransfer("h")} THEN 1 ELSE 0 END slip_flag, NVL(h.slip_flag, 0) source_slip_flag, ({slip}) slip_key,
                   CASE WHEN h.slip_store_no IS NOT NULL THEN {Company("NVL(h.slip_sbs_no, h.sbs_no)")} END slip_company, h.slip_store_no slip_site_key,
                   h.arrived_date, COALESCE(h.clerk_id, h.createdby_id) employee_key, h.created_date occurred, h.post_date posted, h.cms_post_date received_at_hq,
                   h.note notes, CAST(h.modified_date AS DATE) source_modified
            FROM voucher h WHERE {scope} AND {wanted} ORDER BY h.created_date, h.vou_sid
            """, Since))
        {
            if (Number(row, "slip_flag") == 1)
            {
                if (Number(row, "source_slip_flag") != 1)
                {
                    flagged++;
                    row["extra"] = new Dictionary<string, object?> { ["slip_flag_corrected"] = true };   // so an export can put it right in Retail Pro
                }
                if (row["slip_key"] is null && ++unlinked == 1) firstUnlinked = row["document_no"];
            }
            row.Remove("source_slip_flag");
            row["lines"] = lines.Of((string)row["key"]!);
            Emit("receipt_document", row);
        }
        lines.End();
        // One note, not one each: data imported from RP8 can hold decades of these. slip_flag with no transfer_document_id lists them.
        if (unlinked > 0)
            writer.Note("WARNING", "TRANSFER_WITHOUT_SLIP", "receipt_document", null, $"{unlinked} vouchers received a transfer but have no linked slip (the first is {firstUnlinked}). Their stock is added to their stores; if a slip is loaded, it stays in transit.");
        if (flagged > 0)
            writer.Note("INFO", "SLIP_FLAG_SET", "receipt_document", null, $"{flagged} vouchers had no slip flag and no vendor. They are loaded as received transfers, with the flag set.");
        _documents.Add("receipt_document");
    }

    private void Slips()
    {
        // A slip is read again when its voucher changes, because that is how RP9 records its arrival.
        var scope = $"h.sbs_no IN ({_sbs}) AND {InHistory} AND ({Changed("h")} OR EXISTS (SELECT 1 FROM voucher x WHERE x.vou_sid = h.vou_sid AND {Changed("x")}))";
        const string wanted = "NVL(h.held, 0) = 0 AND BITAND(NVL(h.status, 0), 64) = 0 AND h.slip_type = 0";
        foreach (var row in source.Read($"SELECT h.slip_type, h.held, BITAND(NVL(h.status, 0), 64) cancelled, COUNT(*) n FROM slip h WHERE {scope} AND NOT ({wanted}) GROUP BY h.slip_type, h.held, BITAND(NVL(h.status, 0), 64)", Since))
            writer.Note("INFO", "NOT_A_TRANSFER", "transfer_document", null, $"{row["n"]} slips not loaded: {(Number(row, "held") == 1 ? "held" : Number(row, "cancelled") != 0 ? "cancelled" : $"type {row["slip_type"]}")}.");

        const string sign = "CASE WHEN BITAND(NVL(h.proc_status, 0), 32) <> 0 THEN -1 ELSE 1 END";
        const string voucher = "LEFT JOIN voucher v ON v.vou_sid = h.vou_sid AND v.vou_class = 0 AND NVL(v.held, 0) = 0 AND BITAND(NVL(v.status, 0), 64) = 0";
        using var lines = new Children(source.Read($"""
            SELECT TO_CHAR(l.slip_sid) parent, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, {sign} * l.qty line_qty, l.qty doc_line_qty,
                   NVL(l.cost, 0) cost, l.price / {PriceTax} price, l.price * {PriceTaxWt} price_wt
            FROM slip_item l JOIN slip h ON h.slip_sid = l.slip_sid WHERE {scope} AND {wanted} ORDER BY h.created_date, h.slip_sid, l.item_pos
            """, Since));
        // The voucher of a reversing slip is a return voucher or has the same sign as its slip: either way, the slip's sign is the one that counts.
        using var received = new Children(source.Read($"""
            SELECT TO_CHAR(h.slip_sid) parent, TO_CHAR(l.item_sid) variant_key, SUM({sign} * ABS(l.qty)) qty
            FROM vou_item l JOIN slip h ON h.vou_sid = l.vou_sid {voucher.Replace("LEFT JOIN", "JOIN")} WHERE {scope} AND {wanted} GROUP BY h.created_date, h.slip_sid, l.item_sid ORDER BY h.created_date, h.slip_sid, l.item_sid
            """, Since));
        foreach (var row in source.Read($"""
            SELECT {Company("h.sbs_no")} company, TO_CHAR(h.slip_sid) key, 'TRANSFER' document_type,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 16) <> 0 THEN 'REVERSED' ELSE 'POSTED' END status,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 32) <> 0 THEN TO_CHAR(h.ref_slip_sid) END reverses_key,
                   TO_CHAR(h.slip_no) document_no, h.out_store_no site_key, {Company("h.in_sbs_no")} in_company, h.in_store_no in_site_key,
                   h.to_no transfer_order_no, COALESCE(h.clerk_id, h.createdby_id) employee_key, h.created_date occurred, h.post_date posted, h.cms_post_date received_at_hq,
                   CASE WHEN v.vou_sid IS NOT NULL THEN 1 END is_received, v.cms_post_date in_received_at_hq,
                   h.eta_date, h.verified is_verified, h.verif_date verified, h.resolv_date resolved, h.note notes, CAST(h.modified_date AS DATE) source_modified
            FROM slip h {voucher} WHERE {scope} AND {wanted} ORDER BY h.created_date, h.slip_sid
            """, Since))
        {
            var key = (string)row["key"]!;
            var items = lines.Of(key);
            var receivedItems = received.Of(key);
            if (row["is_received"] is not null)
            {
                // The voucher counts items, not slip lines. What arrived over or short goes on the item's last line.
                var arrived = receivedItems.ToDictionary(r => (string)r["variant_key"]!, r => Number(r, "qty") ?? 0);
                foreach (var item in items.GroupBy(l => (string)l["variant_key"]!))
                {
                    var left = arrived.GetValueOrDefault(item.Key);
                    arrived.Remove(item.Key);
                    foreach (var line in item)
                    {
                        line["received_qty"] = line == item.Last() ? left : Number(line, "line_qty") ?? 0;
                        left -= Number(line, "line_qty") ?? 0;
                    }
                }
                if (arrived.Count > 0)
                    writer.Note("WARNING", "RECEIVED_NOT_SENT", "transfer_document", key, $"Slip {row["document_no"]}: {arrived.Count} items were received that aren't on the slip. They are not in the stock movements.");
            }
            row["lines"] = items;
            Emit("transfer_document", row);
        }
        lines.End();
        received.End();
        _documents.Add("transfer_document");
    }

    private void Adjustments()
    {
        const string wanted = "NVL(h.held, 0) = 0 AND h.adj_type = 0";
        var scope = $"h.sbs_no IN ({_sbs}) AND {InHistory} AND {Changed("h")}";
        foreach (var row in source.Read($"SELECT h.adj_type, NVL(h.held, 0) held, COUNT(*) n FROM adjustment h WHERE {scope} AND NOT ({wanted}) GROUP BY h.adj_type, NVL(h.held, 0) ORDER BY 1, 2", Since))
            writer.Note("INFO", "NO_STOCK_EFFECT", "adjustment_document", null, $"{row["n"]} adjustments not loaded: {(Number(row, "held") == 1 ? "held" : Number(row, "adj_type") switch { 1 => "price", 2 => "cost", var other => $"type {other}" })}.");

        using var lines = new Children(source.Read($"""
            SELECT TO_CHAR(l.adj_sid) parent, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, l.orig_value, l.adj_value,
                   NVL(l.adj_value, 0) - NVL(l.orig_value, 0) line_qty, NVL(l.cost, 0) cost, l.price / {PriceTax} price, l.price * {PriceTaxWt} price_wt
            FROM adj_item l JOIN adjustment h ON h.adj_sid = l.adj_sid WHERE {scope} AND {wanted} ORDER BY h.created_date, h.adj_sid, l.item_pos
            """, Since));
        foreach (var row in source.Read($"""
            SELECT {Company("h.sbs_no")} company, TO_CHAR(h.adj_sid) key, CASE h.creating_doc_type WHEN 1 THEN 'ADJ_COUNT' ELSE 'ADJ_QTY' END document_type, 'POSTED' status,
                   TO_CHAR(h.adj_no) document_no, h.store_no site_key, COALESCE(h.clerk_id, h.createdby_id) employee_key, h.created_date occurred, h.post_date posted,
                   h.cms_post_date received_at_hq, TO_CHAR(h.creating_doc_no) creating_document_ref, h.creating_doc_type,
                   (SELECT r.adj_reason_name FROM adj_reason r WHERE r.sbs_no = h.sbs_no AND r.adj_reason_id = h.adj_reason_id) reason,
                   h.note notes, CAST(h.modified_date AS DATE) source_modified
            FROM adjustment h WHERE {scope} AND {wanted} ORDER BY h.created_date, h.adj_sid
            """, Since))
        {
            row["extra"] = new Dictionary<string, object?> { ["reason"] = row["reason"], ["creating_doc_type"] = row["creating_doc_type"] };
            row.Remove("reason");
            row.Remove("creating_doc_type");
            row["lines"] = lines.Of((string)row["key"]!);
            Emit("adjustment_document", row);
        }
        lines.End();
        _documents.Add("adjustment_document");
    }

    /// <summary>RP9's own on hand per store and item, as at the same moment as the documents. Read in full: nothing on it says when it changed.</summary>
    private void Positions() => Simple("stock_position", $"""
        SELECT {Company("q.sbs_no")} company, q.store_no || ':' || q.item_sid key, q.store_no site_key, TO_CHAR(q.item_sid) variant_key, NVL(q.qty, 0) on_hand,
               NVL(q.po_ord_qty, 0) - NVL(q.po_rcvd_qty, 0) on_order, q.min_qty, q.max_qty, v.cost, v.lst_rcvd_cost last_cost, v.vend_list_cost supplier_cost
        FROM invn_sbs_qty q JOIN invn_sbs v ON v.sbs_no = q.sbs_no AND v.item_sid = q.item_sid WHERE q.sbs_no IN ({_sbs}) AND q.store_no < 250
        """);

    // The retail price without and with tax, whichever way the document holds it.
    private const string PriceTax = "(CASE WHEN h.use_vat = 1 THEN 1 + NVL(l.tax_perc, 0) / 100 ELSE 1 END)";
    private const string PriceTaxWt = "(CASE WHEN h.use_vat = 1 THEN 1 ELSE 1 + NVL(l.tax_perc, 0) / 100 END)";
}
