using IntuiMetra.Agents.Contract;

namespace IntuiMetra.Agent.RP9;

/// <summary>
/// RP9 to canonical records. The receipt rules are RP9's own (packages CMS_RP_SUMMARY and view
/// INVOICE_OV), checked against its data on 2026-12-22:
///   INVC_TYPE   0 sale, 2 return; 3/4 check-in/out and 7 high security are till events, never sales; 6 lost sale
///   QTY         signed within its document: a return's +1 adds stock, so net sold = sales - returns
///   STATUS      1 cancelled, 2 normal, 0 changed; on high security 1 is usual and means nothing
///   PROC_STATUS 65536 reversed, 131072 its reversal
///   KIT_FLAG    (Retail Pro help, Packages and Listing Package and Kit Items)
///               1 kit: sold and stocked as itself; its items aren't on the receipt
///               3 package: a heading with the price; its items (5), some perhaps substituted, carry the
///                 money, the cost and the stock, and are what RP9 totals and what sales reports show (Jeff)
///               2 kit broken at the till: neither, RP9 ignores it; its items (4) are sold, and memos move the kit
///   USE_VAT     1 = prices include tax
/// Orders: PO_ITEM and TORD_ITEM hold no quantity. A PO line's is the sum of PO_QTY (RP9's on-order counter
/// adds them the same way). A TO line's is on the origin store's negative TORD_QTY row; Retail Pro lets the
/// stores be allocated more than that.
/// </summary>
internal sealed partial class Rp9Extract(Rp9Source source, AgentWriter writer, int[] subsidiaries, DateTime? since, DateTime? from)
{
    private readonly string _sbs = string.Join(",", subsidiaries);   // parsed as integers

    /// <summary>Company key: the subsidiary number as Retail Pro shows it, e.g. 001.</summary>
    private static string Company(string column) => $"LPAD(TO_CHAR({column}), 3, '0')";

    public void Run()
    {
        var readAt = (string)source.Read("SELECT SYSDATE now FROM dual").Single()["now"]!;
        Lookups();
        Simple("season", "SELECT '' company, TO_CHAR(season_id) key, season_code code, season_name name, begin_date start_date, end_date, active is_active FROM season WHERE season_id <> 0");
        Simple("subsidiary", $"SELECT {Company("sbs_no")} company, TO_CHAR(sbs_no) key, sbs_name name FROM subsidiary WHERE sbs_no IN ({_sbs})");
        // Stores 250 and up are Retail Pro's own (Company, Selection), not places.
        Simple("site", $"""
            SELECT {Company("sbs_no")} company, TO_CHAR(store_no) key, store_no site_no, store_code site_code, store_name name,
                   address1, address2, address3, zip postcode, phone1 phone, active is_active, web_store is_web,
                   CAST(modified_date AS DATE) source_modified
            FROM store WHERE sbs_no IN ({_sbs}) AND store_no < 250
            """);
        Simple("employee", $"""
            SELECT '' company, TO_CHAR(empl_id) key, empl_name employee_code, NVL(rpro_full_name, empl_name) name, active is_active,
                   CAST(modified_date AS DATE) source_modified FROM employee
            """);
        Simple("vendor", $"""
            SELECT {Company("sbs_no")} company, vend_code key, vend_code vendor_code, vend_name name, email_addr email, phone1 phone,
                   vend_lead_time lead_time_days, trade_disc_perc trade_discount_pct, active is_active,
                   CAST(modified_date AS DATE) source_modified FROM vendor WHERE sbs_no IN ({_sbs})
            """);
        Categories();
        Simple("customer", $"""
            SELECT '' company, TO_CHAR(cust_sid) key, TO_CHAR(cust_id) customer_code, first_name, last_name, email_addr email,
                   active is_active, created_date created_source, CAST(modified_date AS DATE) source_modified FROM customer
            """);
        Items();
        Orders("PO");
        Orders("TO");
        Asns();
        writer.End("order_document");
        Sales();
        Vouchers();
        Slips();
        Adjustments();
        Positions();
        // Everything was read as at one moment, so every kind of document has the same watermark.
        foreach (var entity in _documents) writer.End(entity, readAt);
    }

    private readonly List<string> _documents = [];

    // Changed since the last run, less a day for clocks that differ (M43). A store that was offline delivers
    // documents modified long before; the day they reached head office (CMS_POST_DATE) finds those.
    private (string, object) Since => ("since", since?.AddDays(-1) ?? new DateTime(1900, 1, 1));
    private static string Changed(string h) => $"(CAST({h}.modified_date AS DATE) >= :since OR {h}.cms_post_date >= :since)";

    /// <summary>Documents created before the site's history starts aren't loaded (D87): the opening balance covers them.</summary>
    private string InHistory => from is { } day ? $"h.created_date >= DATE '{day:yyyy-MM-dd}'" : "1 = 1";

    private void Lookups()
    {
        string[] tenders = ["CASH", "CHEQUE", "CREDIT_CARD", "OTHER", "ON_ACCOUNT", "STORE_CREDIT", "", "DEPOSIT", "OTHER", "GIFT_CERTIFICATE",
            "GIFT_CARD", "DEBIT_CARD", "FOREIGN_CURRENCY", "CHEQUE", "CHEQUE", "GIFT_CARD", "GIFT_CERTIFICATE", "STORE_CREDIT", "OTHER"];
        for (var i = 0; i < tenders.Length; i++)
            if (tenders[i] != "") writer.Lookup("tender_type", i.ToString(), tenders[i]);
        string[] po = ["PO_DROP_SHIP", "PO_MARKED_FOR", "PO_MULTI_SUB_DROP_SHIP", "PO_MULTI_SUB_MARKED_FOR"];
        for (var i = 0; i < po.Length; i++) writer.Lookup("order_type", "PO:" + i, po[i]);
        writer.Lookup("order_type", "TO:0", "TO_SINGLE_SUB");
        writer.Lookup("order_type", "TO:1", "TO_MULTI_SUB");
    }

    private void Simple(string entity, string sql)
    {
        foreach (var row in source.Read(sql)) Emit(entity, row);
        writer.End(entity);
    }

    private void Emit(string entity, Dictionary<string, object?> row)
    {
        var company = (string?)row["company"] ?? "";   // Oracle reads '' as NULL
        var key = (string)row["key"]!;
        row.Remove("company");
        row.Remove("key");
        writer.Row(entity, company, key, row);
    }

    /// <summary>DCS: department, class and subclass, three characters each. Shorter codes stop at their level.</summary>
    private void Categories()
    {
        var sent = new HashSet<(string, string)>();
        foreach (var row in source.Read($"""
            SELECT {Company("sbs_no")} company, dcs_code, d_name, c_name, s_name, d_long_name, c_long_name, s_long_name, active
            FROM dcs WHERE sbs_no IN ({_sbs}) ORDER BY sbs_no, dcs_code
            """))
        {
            var company = (string)row["company"]!;
            var code = (string)row["dcs_code"]!;
            string? parent = null;
            for (var level = 1; level <= 3 && code.Length > (level - 1) * 3; level++)
            {
                var full = code[..Math.Min(code.Length, level * 3)];
                var prefix = "dcs"[level - 1];
                if (sent.Add((company, full)))
                    writer.Row("product_category", company, full, new Dictionary<string, object?>
                    {
                        ["level"] = level, ["parent_key"] = parent, ["code"] = full[((level - 1) * 3)..], ["full_code"] = full,
                        ["name"] = row[prefix + "_name"] ?? full[((level - 1) * 3)..], ["long_name"] = row[prefix + "_long_name"],
                    });
                parent = full;
            }
        }
        writer.End("product_category");
    }

    private void Items()
    {
        // An item's Style and Item SIDs are the same in every subsidiary (D75): one row each, from the lowest one that has it.
        var items = $"""
            SELECT v.*, ROW_NUMBER() OVER (PARTITION BY v.item_sid ORDER BY v.sbs_no) item_rn,
                   ROW_NUMBER() OVER (PARTITION BY v.style_sid ORDER BY v.sbs_no, v.item_sid) style_rn
            FROM invn_sbs v WHERE v.sbs_no IN ({_sbs})
            """;
        Simple("style", $"""
            SELECT '' company, TO_CHAR(i.style_sid) key, s.style_code, i.description1, i.description2, i.description3, i.description4,
                   {Company("i.sbs_no")} ref_company, i.dcs_code category_key, i.vend_code vendor_key
            FROM ({items}) i LEFT JOIN invn_style s ON s.style_sid = i.style_sid WHERE i.style_rn = 1
            """);
        Simple("product_variant", $"""
            SELECT '' company, TO_CHAR(i.item_sid) key, TO_CHAR(i.style_sid) style_key, i.item_no, TO_CHAR(n.upc) upc, i.alu sku,
                   TRIM(i.description1 || ' ' || i.description2) description, i.siz "size", i.attr attribute,
                   {Company("i.sbs_no")} ref_company, i.dcs_code category_key, i.vend_code vendor_key,
                   i.cost, i.lst_rcvd_cost last_cost, i.vend_list_cost supplier_cost,
                   i.fst_rcvd_date first_received, i.lst_rcvd_date last_received, i.lst_sold_date last_sold, i.active is_active,
                   CASE WHEN BITAND(NVL(i.flag, 0), 2) = 0 THEN 1 ELSE 0 END is_inventory,
                   CAST(i.modified_date AS DATE) source_modified
            FROM ({items}) i LEFT JOIN inventory n ON n.item_sid = i.item_sid WHERE i.item_rn = 1
            """);
    }

    /// <summary>
    /// Purchase and transfer orders with store allocations (D83). Every order is re-read each run:
    /// receiving and sending change the quantity rows, and nothing guarantees the header's stamp moves.
    /// </summary>
    private void Orders(string kind)
    {
        var po = kind == "PO";
        var (header, item, qty, sid, done) = po ? ("po", "po_item", "po_qty", "po_sid", "rcvd_qty") : ("tord", "tord_item", "tord_qty", "to_sid", "sent_qty");
        var headers = source.Read(po
            ? $"""
              SELECT {Company("h.sbs_no")} company, TO_CHAR(h.po_sid) key, h.po_no document_no, 'PO:' || h.po_type type_key, h.store_no site_key,
                     h.vend_code vendor_key, h.shipto_store_no ship_to_key, h.billto_store_no bill_to_key, h.markedfor_store_no marked_for_key,
                     h.clerk_id employee_key, h.created_date occurred, h.shipping_date ship_date, h.cancel_date, h.sent_date,
                     CAST(h.submitted_date AS DATE) submitted_date, h.season_id season_key, h.active is_active, h.held is_held,
                     h.verified is_verified, h.pending_po is_pending, h.approv_status approval_code, h.approvby_id approved_by_key,
                     h.approv_date approved, h.carrier, h.note notes, h.use_vat, TO_CHAR(h.ref_po_sid) ref_order_key,
                     h.cms_post_date received_at_hq, CAST(h.modified_date AS DATE) source_modified
              FROM po h WHERE h.sbs_no IN ({_sbs}) AND {InHistory} ORDER BY h.created_date, h.po_sid
              """
            : $"""
              SELECT {Company("h.sbs_no")} company, TO_CHAR(h.to_sid) key, h.to_no document_no, 'TO:' || h.to_type type_key, h.store_no site_key,
                     h.clerk_id employee_key, h.created_date occurred, h.activate_date, h.active is_active, h.held is_held,
                     h.verified is_verified, h.ref_doc_type, h.ref_doc_no, h.note notes, h.use_vat, TO_CHAR(h.ref_to_sid) ref_order_key,
                     h.cms_post_date received_at_hq, CAST(h.modified_date AS DATE) source_modified
              FROM tord h WHERE h.sbs_no IN ({_sbs}) AND {InHistory} ORDER BY h.created_date, h.to_sid
              """);
        using var lines = new Children(source.Read($"""
            SELECT TO_CHAR(l.{sid}) parent, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, l.price, l.tax_perc, l.cost, l.src_sbs_no
            FROM {item} l JOIN {header} h ON h.{sid} = l.{sid} WHERE h.sbs_no IN ({_sbs}) AND {InHistory} ORDER BY h.created_date, h.{sid}, l.item_pos
            """));
        using var quantities = new Children(source.Read($"""
            SELECT TO_CHAR(q.{sid}) parent, q.item_pos line_no, {Company("q.sbs_no")} company, q.store_no site_key, q.ord_qty ordered, q.{done} fulfilled
            FROM {qty} q JOIN {header} h ON h.{sid} = q.{sid} WHERE h.sbs_no IN ({_sbs}) AND {InHistory} ORDER BY h.created_date, h.{sid}, q.item_pos, q.store_no
            """));

        foreach (var row in headers)
        {
            var key = (string)row["key"]!;
            var vat = Number(row, "use_vat") == 1;
            row.Remove("use_vat");
            row["document_type"] = po ? "PURCHASE_ORDER" : "TRANSFER_ORDER";
            // APPROV_STATUS's numbers aren't confirmed yet: the raw code is kept, not translated.
            if (!po) row["ref_doc_type"] = Number(row, "ref_doc_type") switch { null => null, 3 => "PO", 7 => "VOUCHER", var other => other.ToString() };

            var byLine = quantities.Of(key).GroupBy(q => Number(q, "line_no")).ToDictionary(g => g.Key!.Value, g => g.ToList());
            var singleMarkedFor = po && (string)row["type_key"]! is "PO:1" or "PO:3"
                && byLine.Values.SelectMany(q => q).All(q => Number(q, "site_key") == Number(row, "ship_to_key"));
            var outLines = new List<Dictionary<string, object?>>();
            foreach (var line in lines.Of(key))
            {
                var no = Number(line, "line_no")!.Value;
                var rows = byLine.GetValueOrDefault(no) ?? [];
                // On a TO the negative row is the origin store giving up the total; the positive rows are the stores receiving it.
                var origin = po ? [] : rows.Where(q => Number(q, "ordered") < 0).ToList();
                var allocations = rows.Except(origin).ToList();
                var ordered = allocations.Sum(q => Number(q, "ordered") ?? 0);
                if (origin.Count > 0 && -origin.Sum(q => Number(q, "ordered") ?? 0) is var onLine && onLine != ordered)
                {
                    writer.Note("INFO", "ALLOCATED_NOT_ORDERED", "order_document", key, $"Transfer order {row["document_no"]} line {no}: {onLine} ordered, {ordered} allocated to stores.");
                    ordered = onLine;
                }
                // A single-store marked-for PO holds its quantity at the ship-to store; the store it is for is on the header.
                var markedFor = po && Number(row, "marked_for_key") is not null && singleMarkedFor;
                var price = Number(line, "price") ?? 0;
                var rate = 1 + (Number(line, "tax_perc") ?? 0) / 100;
                outLines.Add(new()
                {
                    ["line_no"] = no, ["variant_key"] = line["variant_key"], ["ordered_qty"] = ordered,
                    ["fulfilled_qty"] = allocations.Sum(q => Number(q, "fulfilled") ?? 0),
                    ["price"] = vat ? price / rate : price, ["price_wt"] = vat ? price : price * rate, ["cost"] = line["cost"],
                    ["allocations"] = allocations.Select(q => new Dictionary<string, object?>
                    {
                        ["company"] = q["company"], ["site_key"] = markedFor ? row["marked_for_key"] : q["site_key"],
                        ["held_at_key"] = markedFor ? q["site_key"] : null,
                        ["ordered_qty"] = Number(q, "ordered") ?? 0, ["fulfilled_qty"] = Number(q, "fulfilled") ?? 0,
                    }).ToList(),
                });
            }
            row["lines"] = outLines;
            Emit("order_document", row);
        }
        lines.End();
        quantities.End();
    }

    private void Sales()
    {
        var scope = $"h.sbs_no IN ({_sbs}) AND {InHistory} AND {Changed("h")}";
        // Only real sales become documents. Reversed receipts and their reversals are both kept: they net to nothing.
        // High-security and check-in/out receipts are loaded too, as till events: reportable, but never sales.
        const string tillEvent = "h.invc_type IN (3, 4, 7, 10, 11, 12, 13)";
        const string wanted = $"(NVL(h.held, 0) = 0 AND ((h.invc_type IN (0, 2) AND NVL(h.status, 0) <> 1) OR {tillEvent}))";
        var sale = $"{scope} AND {wanted}";

        foreach (var row in source.Read($"""
            SELECT kind, COUNT(*) n FROM (
                SELECT CASE WHEN h.held = 1 THEN 'held' WHEN h.invc_type = 6 THEN 'lost sale' WHEN h.status = 1 THEN 'cancelled' ELSE 'unknown type ' || h.invc_type END kind
                FROM invoice h WHERE {scope} AND NOT {wanted}) GROUP BY kind ORDER BY kind
            """, Since))
            writer.Note("INFO", "NOT_A_SALE", "sales_document", null, $"{row["n"]} receipts not loaded: {row["kind"]}.");

        const string sign = "CASE WHEN h.invc_type = 2 THEN -1 ELSE 1 END";
        const string net = "(1 - NVL(h.disc_perc, 0) / 100)";   // the receipt's % discount, spread over its lines as RP9's reports do
        using var lines = new Children(source.Read($"""
            SELECT x.parent, x.line_no, x.variant_key, x.employee_key, x.sgn * x.qty line_qty, x.qty doc_line_qty,
                   x.kit_flag, x.pkg_item_key, x.pkg_seq_no, x.not_stocked,
                   x.orig doc_line_orig_price, x.orig_wt doc_line_orig_price_wt, x.net * x.price doc_line_price, x.net * x.price_wt doc_line_price_wt,
                   x.sgn * x.qty * x.orig doc_line_ext_orig_price, x.sgn * x.qty * x.orig_wt doc_line_ext_orig_price_wt,
                   x.sgn * x.qty * (x.orig - x.net * x.price) doc_line_ext_discount, x.sgn * x.qty * (x.orig_wt - x.net * x.price_wt) doc_line_ext_discount_wt,
                   x.sgn * x.qty * x.net * x.price doc_line_ext_price, x.sgn * x.qty * x.net * x.price_wt doc_line_ext_price_wt,
                   x.cost doc_line_cost, x.sgn * x.qty * x.cost doc_line_ext_cost, x.sgn * x.qty * (x.net * x.price - x.cost) doc_line_ext_margin
            FROM (SELECT TO_CHAR(l.invc_sid) parent, h.created_date, l.invc_sid, l.item_pos line_no, TO_CHAR(l.item_sid) variant_key, l.clerk_id employee_key,
                         {sign} sgn, {net} net, l.qty, NVL(l.cost, 0) cost,
                         NVL(l.kit_flag, 0) kit_flag, TO_CHAR(l.pkg_item_sid) pkg_item_key, l.pkg_seq_no,
                         (SELECT 1 FROM invn_sbs v WHERE v.sbs_no = h.sbs_no AND v.item_sid = l.item_sid AND BITAND(NVL(v.flag, 0), 2) <> 0) not_stocked,
                         CASE WHEN h.use_vat = 1 THEN l.price - NVL(l.tax_amt, 0) ELSE l.price END price,
                         CASE WHEN h.use_vat = 1 THEN l.price ELSE l.price + NVL(l.tax_amt, 0) + NVL(l.tax_amt2, 0) END price_wt,
                         CASE WHEN h.use_vat = 1 THEN l.orig_price - NVL(l.orig_tax_amt, 0) ELSE l.orig_price END orig,
                         CASE WHEN h.use_vat = 1 THEN l.orig_price ELSE l.orig_price + NVL(l.orig_tax_amt, 0) + NVL(l.orig_tax_amt2, 0) END orig_wt
                  FROM invc_item l JOIN invoice h ON h.invc_sid = l.invc_sid
                  WHERE {sale}) x
            ORDER BY x.created_date, x.invc_sid, x.line_no
            """, Since));
        using var tenders = new Children(source.Read($"""
            SELECT TO_CHAR(t.invc_sid) parent, t.tender_type tender_key, {sign} * t.amt amount, {sign} * t.taken taken, {sign} * t.given given
            FROM invc_tender t JOIN invoice h ON h.invc_sid = t.invc_sid WHERE {sale} ORDER BY h.created_date, h.invc_sid, t.tender_type, t.tender_no
            """, Since));

        foreach (var row in source.Read($"""
            SELECT {Company("h.sbs_no")} company, TO_CHAR(h.invc_sid) key, CASE WHEN h.invc_type = 0 THEN 'SALE' WHEN h.invc_type = 2 THEN 'RETURN' WHEN h.invc_type = 3 THEN 'CHECK_IN' WHEN h.invc_type = 4 THEN 'CHECK_OUT'
                        WHEN h.invc_type = 10 THEN 'REGISTER_OPEN' WHEN h.invc_type = 11 THEN 'REGISTER_CLOSE' WHEN h.invc_type = 12 THEN 'PAID_OUT' WHEN h.invc_type = 13 THEN 'MANAGER_OVERRIDE'
                        ELSE DECODE(h.hisec_type, 1, 'EXIT_POS', 2, 'DRAWER_OPEN', 3, 'REBOOT', 4, 'CASH_DROP', 5, 'MANAGER_OVERRIDE', 10, 'REGISTER_OPEN',
                                    11, 'REGISTER_CLOSE', 12, 'PAID_OUT', 13, 'PAID_IN', 14, 'MISC_DRAWER_OPEN', 'SECURITY_OTHER') END document_type,
                   CASE WHEN {tillEvent} THEN 1 END till_event, h.invc_type || ':' || h.hisec_type event_code,
                   (SELECT r.disbur_reason_name FROM disbur_reason r WHERE r.sbs_no = h.sbs_no AND r.disb_reason_id = h.disb_reason_id) event_reason,
                   (SELECT MAX(CASE WHEN c.comment_no = 1 THEN TRIM(c.comments) END) FROM invc_comment c WHERE c.invc_sid = h.invc_sid) comment1,
                   (SELECT MAX(CASE WHEN c.comment_no = 2 THEN TRIM(c.comments) END) FROM invc_comment c WHERE c.invc_sid = h.invc_sid) comment2,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 65536) <> 0 THEN 'REVERSED' ELSE 'POSTED' END status,
                   TO_CHAR(h.invc_no) document_no, h.store_no site_key, h.workstation till_code, h.drawer_no, h.created_date occurred, h.post_date posted,
                   h.cms_post_date received_at_hq, TO_CHAR(h.cust_sid) customer_key, h.cashier_id cashier_key,
                   CASE WHEN {tillEvent} THEN COALESCE(h.clerk_id, h.createdby_id, h.cashier_id) ELSE h.clerk_id END employee_key,
                   CASE WHEN BITAND(NVL(h.proc_status, 0), 131072) <> 0 THEN TO_CHAR(h.ref_invc_sid) END reverses_key,
                   CASE WHEN NVL(h.disc_perc, 0) = 0 THEN {sign} * NVL(h.disc_amt, 0) ELSE 0 END header_discount_wt,
                   {sign} * NVL((SELECT SUM(f.amt) FROM invc_fee f WHERE f.invc_sid = h.invc_sid), 0) fee_wt,
                   {sign} * NVL(h.rounding_offset, 0) rounding, h.note notes, CAST(h.modified_date AS DATE) source_modified
            FROM invoice h WHERE {sale} ORDER BY h.created_date, h.invc_sid
            """, Since))
        {
            var key = (string)row["key"]!;
            row["lines"] = KitRoles(key, row["document_no"], lines.Of(key));
            row["tenders"] = tenders.Of(key);
            var isEvent = row["till_event"] is not null;
            if (isEvent)
            {
                foreach (var line in (List<Dictionary<string, object?>>)row["lines"]!) line["counts_as_sale"] = line["affects_stock"] = false;
                var notes = new[] { row["notes"], row["comment1"], row["comment2"] }.OfType<string>().Where(t => t.Trim() != "").Distinct();
                row["notes"] = string.Join("; ", notes) is { Length: > 0 } text ? text : null;
                row["extra"] = new Dictionary<string, object?> { ["event_code"] = row["event_code"], ["reason"] = row["event_reason"] };
                row["till_event"] = true;
                if ((string)row["document_type"]! == "SECURITY_OTHER")
                    writer.Note("WARNING", "UNKNOWN_TILL_EVENT", "sales_document", key, $"Receipt {row["document_no"]} has type {row["event_code"]}, which isn't known. Loaded as another security event.");
            }
            foreach (var name in new[] { "event_code", "event_reason", "comment1", "comment2" }) row.Remove(name);
            if (!isEvent) row.Remove("till_event");
            Emit("sales_document", row);
        }
        lines.End();
        tenders.End();
        _documents.Add("sales_document");
    }

    /// <summary>
    /// What each line is to a kit or package, whether it is a sale and whether it moves stock. A package and
    /// its items carry the same money, so counting both would double it.
    /// </summary>
    private List<Dictionary<string, object?>> KitRoles(string key, object? documentNo, List<Dictionary<string, object?>> lines)
    {
        foreach (var line in lines)
        {
            line["affects_stock"] = line["not_stocked"] is null;   // a service or fee item is sold, but has no stock
            line.Remove("not_stocked");
            var flag = (int)(Number(line, "kit_flag") ?? 0);
            if (flag is >= 1 and <= 5)
            {
                var parent = flag < 4 ? null : lines.FirstOrDefault(p => (int)(Number(p, "kit_flag") ?? 0) is >= 1 and <= 3
                    && Equals(p["pkg_item_key"], line["pkg_item_key"]) && Equals(p["pkg_seq_no"], line["pkg_seq_no"]));
                if (flag >= 4 && parent is null)
                    writer.Note("WARNING", "KIT_ITEM_ALONE", "sales_document", key, $"Receipt {documentNo} line {line["line_no"]} is a kit or package item without its kit or package.");
                line["kit_role"] = flag switch { 1 => "KIT", 2 => "BROKEN_KIT", 3 => "PACKAGE", 4 => "KIT_ITEM", _ => "PACKAGE_ITEM" };
                line["parent_line_no"] = parent?["line_no"];
                // A kit item is only listed when its kit was broken; were it under a whole kit, the kit would be the sale.
                var soldItem = flag == 4 && (parent is null || Number(parent, "kit_flag") != 1);
                line["counts_as_sale"] = flag is 1 or 5 || soldItem;
                line["affects_stock"] = (flag is 1 or 5 || soldItem) && Equals(line["affects_stock"], true);
            }
        }
        foreach (var line in lines) { line.Remove("kit_flag"); line.Remove("pkg_item_key"); line.Remove("pkg_seq_no"); }
        return lines;
    }

    private static decimal? Number(Dictionary<string, object?> row, string name) =>
        row.GetValueOrDefault(name) is { } value ? Convert.ToDecimal(value) : null;

    /// <summary>
    /// The child rows of each parent, read alongside the parents so that only one document is in memory at a
    /// time. Both queries must be in the same order (created date, then SID), and every parent must be asked
    /// for. A child left over means they weren't, and stops the run: it would otherwise be lost unnoticed.
    /// </summary>
    private sealed class Children : IDisposable
    {
        private readonly IEnumerator<Dictionary<string, object?>> _rows;
        private bool _more;

        public Children(IEnumerable<Dictionary<string, object?>> rows)
        {
            _rows = rows.GetEnumerator();
            _more = _rows.MoveNext();
        }

        public List<Dictionary<string, object?>> Of(string key)
        {
            var found = new List<Dictionary<string, object?>>();
            for (; _more && (string)_rows.Current["parent"]! == key; _more = _rows.MoveNext())
            {
                _rows.Current.Remove("parent");
                found.Add(_rows.Current);
            }
            return found;
        }

        public void End()
        {
            if (_more) throw new InvalidDataException($"Lines of document {_rows.Current["parent"]} came out of order.");
        }

        public void Dispose() => _rows.Dispose();
    }
}
