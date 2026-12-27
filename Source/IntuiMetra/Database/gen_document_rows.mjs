// Generates the dashboard views report.*_rows (M51) into document_rows.sql.
//   node gen_document_rows.mjs   (then apply document_rows.sql; spike_setup.sql includes it)
// One view per document type: a HEADER row per document (line 0) carrying the header totals once,
// a LINE row per line, and (sales) a TENDER row per tender. Every row carries the document's
// identifiers; each measure lives on one row kind only, so DevExpress can total anything without
// counting twice, and lines can be compared with header totals (Jeff's FlexQuery principle).
// Each branch joins the header itself (no CTE) so filters on dates and locations reach the tables.
import fs from 'node:fs';

const T = { text: 'text', int: 'integer', num: 'numeric', date: 'date', time: 'time(0) without time zone', ts: 'timestamp without time zone' };

// The location's identifiers, by alias prefix (s = the document's location).
const siteCols = (a, p = '') => [
  [`${p}site_id`, 'text', `${a}.site_id`], [`${p}site_code`, 'text', `${a}.site_code`], [`${p}site_name`, 'text', `${a}.site_name`],
  [`${p}corporation_code`, 'text', `${a}.corporation_code`], [`${p}corporation_name`, 'text', `${a}.corporation_name`],
  [`${p}company_code`, 'text', `${a}.company_code`], [`${p}company_name`, 'text', `${a}.company_name`],
  [`${p}country_code`, 'text', `${a}.country_code`], [`${p}country_name`, 'text', `${a}.country_name`],
  [`${p}brand_code`, 'text', `${a}.brand_code`], [`${p}brand_name`, 'text', `${a}.brand_name`],
  [`${p}region_code`, 'text', `${a}.region_code`], [`${p}region_name`, 'text', `${a}.region_name`],
  [`${p}sector_code`, 'text', `${a}.sector_code`], [`${p}sector_name`, 'text', `${a}.sector_name`],
  [`${p}channel_code`, 'text', `${a}.channel_code`], [`${p}channel_name`, 'text', `${a}.channel_name`],
  [`${p}site_type_code`, 'text', `${a}.site_type_code`], [`${p}site_type_name`, 'text', `${a}.site_type_name`],
];
// The item's identifiers (LINE rows only).
const itemCols = [
  ['sku', 'text', 'vc.sku'], ['upc', 'text', 'vc.upc'], ['item_description', 'text', 'vc.item_description'],
  ['style_code', 'text', 'vc.style_code'], ['style_description', 'text', 'vc.style_description'], ['size', 'text', 'vc.size'], ['attribute', 'text', 'vc.attribute'],
  ['category_l1_code', 'text', 'vc.category_l1_code'], ['category_l1_name', 'text', 'vc.category_l1_name'],
  ['category_l2_code', 'text', 'vc.category_l2_code'], ['category_l2_name', 'text', 'vc.category_l2_name'],
  ['category_l3_code', 'text', 'vc.category_l3_code'], ['category_l3_name', 'text', 'vc.category_l3_name'],
  ['vendor_code', 'text', 'vc.vendor_code'], ['vendor_name', 'text', 'vc.vendor_name'],
];
const itemJoin = 'LEFT JOIN core.v_variant_context vc ON vc.variant_id = l.variant_id';
const common = (h) => [
  ['document_id', 'text', `${h}.id`], ['document_no', 'text', `${h}.document_no`], ['document_type', 'text', 'dt.code'], ['document_status', 'text', 'ds.code'],
  ['business_date', 'date', `${h}.business_date`], ['business_time', 'time', `${h}.business_time`], ['occurred_local', 'ts', `${h}.occurred_local`],
];
const commonJoins = (h) => [
  `JOIN core.v_site_context s ON s.site_id = ${h}.site_id`,
  `LEFT JOIN core.document_type dt ON dt.id = ${h}.document_type_id`,
  `LEFT JOIN core.document_status ds ON ds.id = ${h}.status_id`,
  `LEFT JOIN core.employee em ON em.id = ${h}.employee_id`,
];
const employee = [['employee_code', 'text', 'em.employee_code'], ['employee_name', 'text', 'em.name']];

const views = [
  {
    name: 'report.sales_rows', table: 'core.sales_document', where: "dt.doc_class = 'SALES'",
    comment: 'Sales documents for dashboards: a HEADER row per document (line 0, header totals once), LINE rows, TENDER rows; every row has the document identifiers, each measure one row kind only. Till events (cash drops, abandoned receipts...) are in report.till_event_rows.',
    context: [
      ...employee,
      ['till_code', 'text', 'h.till_code'], ['workstation_code', 'text', 'ws.workstation_code'],
      ['customer_code', 'text', 'cu.customer_code'], ['customer_name', 'text', "coalesce(nullif(cu.company_name, ''), nullif(trim(concat_ws(' ', cu.first_name, cu.last_name)), ''))"],
      ['cashier_code', 'text', 'ca.employee_code'], ['cashier_name', 'text', 'ca.name'], ['currency_code', 'text', 'cur.code'],
    ],
    joins: ['LEFT JOIN core.workstation ws ON ws.id = h.workstation_id', 'LEFT JOIN core.customer cu ON cu.id = h.customer_id',
      'LEFT JOIN core.employee ca ON ca.id = h.cashier_id', 'LEFT JOIN core.currency cur ON cur.id = h.currency_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [
        ['documents', 'int', '1'], ['doc_subtotal', 'num', 'h.subtotal'], ['doc_subtotal_wt', 'num', 'h.subtotal_wt'],
        ['doc_line_subtotal', 'num', 'h.line_subtotal'], ['doc_subtotal_diff', 'num', 'h.subtotal_diff'],
        ['doc_header_discount', 'num', 'h.header_discount'], ['doc_total_discount', 'num', 'h.total_discount'],
        ['doc_fee', 'num', 'h.fee'], ['doc_shipping', 'num', 'h.shipping'], ['doc_tax', 'num', 'h.total_tax'], ['doc_rounding', 'num', 'h.rounding'],
        ['doc_total', 'num', 'h.total'], ['doc_total_wt', 'num', 'h.total_wt'], ['doc_item_count', 'num', 'h.item_count'], ['doc_tender_total', 'num', 'h.tender_total']] },
      LINE: { from: `JOIN core.sales_document_line l ON l.document_id = h.id AND l.counts_as_sale ${itemJoin} LEFT JOIN core.sales_document_line pl ON pl.id = l.parent_line_id AND pl.kit_role = 'PACKAGE' LEFT JOIN core.v_variant_context pv ON pv.variant_id = pl.variant_id LEFT JOIN core.employee le ON le.id = l.employee_id LEFT JOIN core.reason_code rr ON rr.id = l.return_reason_id LEFT JOIN core.reason_code dr ON dr.id = l.discount_reason_id`,
        row: 'l.id', line: 'l.line_no', cols: [
        ['line_kind', 'text', 'l.line_kind'], ...itemCols, ['line_description', 'text', 'l.description'],
        // A package's items are its sales; the package itself is named on each of them.
        ['kit_role', 'text', 'l.kit_role'], ['package_line_no', 'int', 'pl.line_no'], ['package_sku', 'text', 'pv.sku'], ['package_description', 'text', 'pv.item_description'],
        ['sales_person_code', 'text', 'le.employee_code'], ['discount_reason', 'text', 'dr.code'], ['return_reason', 'text', 'rr.code'],
        ['lines', 'int', '1'], ['units', 'num', 'l.line_qty'], ['unit_price', 'num', 'l.line_price'], ['unit_price_wt', 'num', 'l.line_price_wt'],
        ['net_sales', 'num', 'l.line_ext_price'], ['gross_sales', 'num', 'l.line_ext_price_wt'], ['original_sales', 'num', 'l.line_ext_orig_price'],
        ['line_discount', 'num', 'l.line_ext_discount'], ['line_tax', 'num', 'l.line_ext_tax'], ['cost', 'num', 'l.line_ext_cost'], ['margin', 'num', 'l.line_ext_margin']] },
      TENDER: { from: 'JOIN core.sales_tender t ON t.document_id = h.id LEFT JOIN core.tender_type tt ON tt.id = t.tender_type_id LEFT JOIN core.card_brand cb ON cb.id = t.card_brand_id LEFT JOIN core.currency tc ON tc.id = t.currency_id',
        row: 't.id', line: 'NULL', cols: [
        ['tender_seq', 'int', 't.seq'], ['tender_type', 'text', 'tt.name'], ['card_brand', 'text', 'cb.name'], ['tender_currency', 'text', 'tc.code'],
        ['tenders', 'int', '1'], ['tender_amount', 'num', 't.amount'], ['tender_taken', 'num', 't.taken'], ['tender_given', 'num', 't.given'], ['tender_fc_amount', 'num', 't.fc_amount']] },
    },
  },
  {
    // Not one total across types: a cash drop, a paid-in and an abandoned receipt's value mean different things.
    name: 'report.till_event_rows', table: 'core.sales_document', where: "dt.doc_class = 'TILL_EVENT'",
    comment: 'Till events that are not sales (cash drops, paid in/out, drawer and register opens, abandoned receipts, reboots, employee check-in/out): a HEADER row per event, LINE rows (what was on an abandoned receipt), TENDER rows. drawer_change is signed: cash leaving the drawer is negative.',
    context: [
      ...employee, ['event_type', 'text', 'dt.name'],
      ['till_code', 'text', 'h.till_code'], ['drawer_no', 'int', 'h.drawer_no'], ['cashier_code', 'text', 'ca.employee_code'], ['cashier_name', 'text', 'ca.name'],
      ['reason', 'text', "coalesce(rc.name, h.extra->>'reason')"], ['notes', 'text', 'h.notes'], ['source_event_code', 'text', "h.extra->>'event_code'"],
    ],
    joins: ['LEFT JOIN core.employee ca ON ca.id = h.cashier_id', 'LEFT JOIN core.reason_code rc ON rc.id = h.reason_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['events', 'int', '1'], ['doc_item_count', 'num', 'h.item_count'], ['doc_item_value_wt', 'num', 'h.subtotal_wt']] },
      LINE: { from: `JOIN core.sales_document_line l ON l.document_id = h.id AND l.kit_role IS DISTINCT FROM 'PACKAGE' AND l.kit_role IS DISTINCT FROM 'BROKEN_KIT' ${itemJoin}`,
        row: 'l.id', line: 'l.line_no', cols: [...itemCols, ['lines', 'int', '1'], ['units', 'num', 'l.line_qty'], ['unit_price_wt', 'num', 'l.line_price_wt'], ['value_wt', 'num', 'l.line_ext_price_wt']] },
      TENDER: { from: 'JOIN core.sales_tender t ON t.document_id = h.id LEFT JOIN core.tender_type tt ON tt.id = t.tender_type_id',
        row: 't.id', line: 'NULL', cols: [['tender_type', 'text', 'tt.name'], ['tenders', 'int', '1'], ['tender_amount', 'num', 't.amount'],
        ['drawer_change', 'num', "CASE dt.code WHEN 'CASH_DROP' THEN -abs(t.amount) WHEN 'PAID_OUT' THEN -abs(t.amount) WHEN 'PAID_IN' THEN abs(t.amount) END"]] },
    },
  },
  {
    name: 'report.receipt_rows', table: 'core.receipt_document', where: 'NOT h.slip_flag',
    comment: 'Receipts from vendors (vouchers) for dashboards; received transfers are in report.transfer_rows: a HEADER row per document (line 0, header totals once) and LINE rows.',
    context: [...employee, ['vendor_code', 'text', 've.vendor_code'], ['vendor_name', 'text', 've.name'], ['vendor_invoice_no', 'text', 'h.vendor_invoice_no'],
      ['po_no', 'text', 'h.po_no'], ['asn_no', 'text', 'h.asn_no'], ['asn_date', 'date', 'an.business_date'], ['arrived_date', 'date', 'h.arrived_date'], ['currency_code', 'text', 'cur.code']],
    joins: ['LEFT JOIN core.vendor ve ON ve.id = h.vendor_id', 'LEFT JOIN core.currency cur ON cur.id = h.currency_id', 'LEFT JOIN core.order_document an ON an.id = h.asn_document_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [
        ['documents', 'int', '1'], ['doc_subtotal', 'num', 'h.subtotal'], ['doc_line_subtotal', 'num', 'h.line_subtotal'], ['doc_subtotal_diff', 'num', 'h.subtotal_diff'],
        ['doc_header_discount', 'num', 'h.header_discount'], ['doc_total_discount', 'num', 'h.total_discount'], ['doc_freight', 'num', 'h.freight'], ['doc_fee', 'num', 'h.fee'],
        ['doc_tax', 'num', 'h.total_tax'], ['doc_total', 'num', 'h.total'], ['doc_total_wt', 'num', 'h.total_wt'], ['doc_total_qty', 'num', 'h.total_qty']] },
      LINE: { from: `JOIN core.receipt_document_line l ON l.document_id = h.id ${itemJoin}`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols.filter(c => !c[0].startsWith('vendor')),
        ['lines', 'int', '1'], ['units', 'num', 'l.line_qty'], ['ordered_units', 'num', 'l.ordered_qty'], ['unit_cost', 'num', 'l.line_cost'],
        ['ext_cost', 'num', 'l.line_ext_cost'], ['ext_cost_wt', 'num', 'l.line_ext_cost_wt'], ['line_tax', 'num', 'l.line_ext_tax'],
        ['line_discount', 'num', 'l.line_ext_discount'], ['line_shipping', 'num', 'l.line_ext_shipping'], ['unit_price', 'num', 'l.line_price']] },
    },
  },
  {
    name: 'report.transfer_rows', table: 'core.transfer_document',
    comment: 'Transfers (slips) for dashboards: a HEADER row per document (line 0, header totals once) and LINE rows; the out location\'s identifiers plus the in location\'s.',
    context: [...employee, ...siteCols('si', 'in_').filter(c => /site_(id|code|name)$|company_name|brand_name|region_name|sector_name/.test(c[0])),
      ['transfer_order_no', 'text', 'h.transfer_order_no'], ['eta_date', 'date', 'h.eta_date'], ['is_verified', 'text', "CASE WHEN h.is_verified THEN 'Yes' ELSE 'No' END"],
      ['in_transit', 'text', "CASE WHEN h.in_stock_date IS NULL THEN 'Yes' ELSE 'No' END"], ['in_stock_date', 'date', 'h.in_stock_date'],
      ['asn_no', 'text', "(SELECT string_agg(r.asn_no::text, ', ') FROM core.receipt_document r WHERE r.transfer_document_id = h.id)"],
      ['received_voucher_no', 'text', "(SELECT string_agg(r.document_no::text, ', ') FROM core.receipt_document r WHERE r.transfer_document_id = h.id)"]],
    joins: ['JOIN core.v_site_context si ON si.site_id = h.in_site_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['documents', 'int', '1'], ['doc_subtotal', 'num', 'h.subtotal'], ['doc_line_subtotal', 'num', 'h.line_subtotal'],
        ['doc_subtotal_diff', 'num', 'h.subtotal_diff'], ['doc_total_qty', 'num', 'h.total_qty']] },
      LINE: { from: `JOIN core.transfer_document_line l ON l.document_id = h.id ${itemJoin}`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols, ['lines', 'int', '1'], ['units', 'num', 'l.line_qty'], ['received_units', 'num', 'l.received_qty'], ['unit_cost', 'num', 'l.line_cost'], ['ext_cost', 'num', 'l.line_ext_cost'],
        ['unit_price', 'num', 'l.line_price'], ['unit_price_wt', 'num', 'l.line_price_wt']] },
    },
  },
  {
    name: 'report.order_rows', table: 'core.order_document',
    comment: 'Orders (purchase, sales, transfer) for dashboards: a HEADER row per document (line 0, header totals once), LINE rows, and ALLOCATION rows (qty per store under each PO / TO line, D83).',
    context: [...employee, ['order_type', 'text', 'ot.code'], ['order_type_name', 'text', 'ot.name'], ['order_status', 'text', 'h.order_status'],
      ['vendor_code', 'text', 've.vendor_code'], ['vendor_name', 'text', 've.name'], ['customer_code', 'text', 'cu.customer_code'],
      ['customer_name', 'text', "coalesce(nullif(cu.company_name, ''), nullif(trim(concat_ws(' ', cu.first_name, cu.last_name)), ''))"],
      ['counterpart_site_code', 'text', 'cs.site_code'], ['counterpart_site_name', 'text', 'cs.site_name'],
      ['expected_date', 'date', 'h.expected_date'], ['ship_date', 'date', 'h.ship_date'], ['cancel_date', 'date', 'h.cancel_date'], ['currency_code', 'text', 'cur.code'],
      // D83: PO / TO type attributes, the header's stores, approval. Multi-store from all the allocations (a count only).
      ['order_delivery', 'text', 'ot.delivery'], ['subsidiary_span', 'text', 'ot.subsidiary_span'],
      ['multi_store', 'text', "CASE WHEN core.order_store_count(h.id) > 1 THEN 'Yes' ELSE 'No' END"],
      ['ship_to_site_code', 'text', 'sts.site_code'], ['ship_to_site_name', 'text', 'sts.site_name'],
      ['marked_for_site_code', 'text', 'mfs.site_code'], ['marked_for_site_name', 'text', 'mfs.site_name'],
      ['approval_status', 'text', 'h.approval_status'], ['is_held', 'text', "CASE WHEN h.is_held THEN 'Yes' ELSE 'No' END"],
      ['is_pending', 'text', "CASE WHEN h.is_pending THEN 'Yes' ELSE 'No' END"], ['season_code', 'text', 'sn.code'], ['season_name', 'text', 'sn.name'],
      ['sent_date', 'date', 'h.sent_date'], ['ref_doc_type', 'text', 'h.ref_doc_type'], ['ref_doc_no', 'text', 'h.ref_doc_no'],
      // An ASN's receiving voucher (D86).
      ['received_voucher_no', 'text', "(SELECT string_agg(r.document_no::text, ', ') FROM core.receipt_document r WHERE r.asn_document_id = h.id)"]],
    joins: ['LEFT JOIN core.order_type ot ON ot.id = h.order_type_id', 'LEFT JOIN core.vendor ve ON ve.id = h.vendor_id', 'LEFT JOIN core.customer cu ON cu.id = h.customer_id',
      'LEFT JOIN core.v_site_context cs ON cs.site_id = h.counterpart_site_id', 'LEFT JOIN core.currency cur ON cur.id = h.currency_id',
      'LEFT JOIN core.v_site_context sts ON sts.site_id = h.ship_to_site_id', 'LEFT JOIN core.v_site_context mfs ON mfs.site_id = h.marked_for_site_id',
      'LEFT JOIN core.season sn ON sn.id = h.season_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['documents', 'int', '1'], ['doc_total_qty', 'num', 'h.total_qty'], ['doc_subtotal', 'num', 'h.subtotal'],
        ['doc_line_subtotal', 'num', 'h.line_subtotal'], ['doc_subtotal_diff', 'num', 'h.subtotal_diff'], ['doc_total_cost', 'num', 'h.total_cost'], ['doc_deposit_total', 'num', 'h.deposit_total']] },
      LINE: { from: `JOIN core.order_document_line l ON l.document_id = h.id ${itemJoin}`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols.map(c => c[0].startsWith('vendor') ? ['item_' + c[0], c[1], c[2]] : c), ['line_expected_date', 'date', 'l.expected_date'],
        ['lines', 'int', '1'], ['ordered_units', 'num', 'l.ordered_qty'], ['fulfilled_units', 'num', 'l.fulfilled_qty'], ['cancelled_units', 'num', 'l.cancelled_qty'],
        ['outstanding_units', 'num', 'l.outstanding_qty'], ['unit_cost', 'num', 'l.line_cost'], ['unit_price', 'num', 'l.line_price'],
        ['ordered_ext_cost', 'num', 'l.ordered_qty * l.line_cost'], ['outstanding_ext_cost', 'num', 'l.outstanding_qty * l.line_cost']] },
      // D83: one row per store allocation, under its line; the line's item identifiers plus the store's.
      ALLOCATION: { from: `JOIN core.order_document_line l ON l.document_id = h.id JOIN core.order_line_allocation al ON al.line_id = l.id ${itemJoin} JOIN core.v_site_context das ON das.site_id = al.dest_site_id`,
        row: 'al.id', line: 'l.line_no', cols: [
        ...itemCols.map(c => c[0].startsWith('vendor') ? ['item_' + c[0], c[1], c[2]] : c), ['line_expected_date', 'date', 'l.expected_date'],
        ...siteCols('das', 'alloc_').filter(c => /site_(id|code|name)$|company_name|brand_name|region_name|sector_name|site_type_code/.test(c[0])),
        ['allocations', 'int', '1'], ['alloc_ordered_units', 'num', 'al.ordered_qty'], ['alloc_fulfilled_units', 'num', 'al.fulfilled_qty'],
        ['alloc_cancelled_units', 'num', 'al.cancelled_qty'], ['alloc_outstanding_units', 'num', 'al.outstanding_qty'],
        ['alloc_ordered_ext_cost', 'num', 'al.ordered_qty * l.line_cost'], ['alloc_outstanding_ext_cost', 'num', 'al.outstanding_qty * l.line_cost']] },
    },
  },
  {
    name: 'report.adjustment_rows', table: 'core.adjustment_document',
    comment: 'Adjustments (quantity, count, cost, price) for dashboards: a HEADER row per document (line 0, header totals once) and LINE rows.',
    context: [...employee, ['reason', 'text', 'rc.code'], ['reason_name', 'text', "coalesce(rc.name, h.extra->>'reason')"]],
    joins: ['LEFT JOIN core.reason_code rc ON rc.id = h.reason_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['documents', 'int', '1'], ['doc_orig_ext_cost', 'num', 'h.total_orig_ext_cost'], ['doc_adj_ext_cost', 'num', 'h.total_adj_ext_cost']] },
      LINE: { from: `JOIN core.adjustment_document_line l ON l.document_id = h.id ${itemJoin} LEFT JOIN core.reason_code lr ON lr.id = l.reason_id`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols, ['line_reason', 'text', 'lr.code'], ['lines', 'int', '1'], ['units', 'num', 'l.line_qty'], ['orig_value', 'num', 'l.orig_value'], ['adj_value', 'num', 'l.adj_value'],
        ['unit_cost', 'num', 'l.line_cost'], ['unit_price', 'num', 'l.line_price']] },
    },
  },
  {
    name: 'report.stock_count_rows', table: 'core.stock_balance_document',
    comment: 'Stock counts and balances for dashboards: a HEADER row per document (line 0, header totals once) and LINE rows.',
    context: [...employee, ['mode', 'text', 'h.mode'], ['count_scope', 'text', 'h.scope'], ['reason', 'text', 'rc.code']],
    joins: ['LEFT JOIN core.reason_code rc ON rc.id = h.reason_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['documents', 'int', '1'], ['doc_line_count', 'num', 'h.line_count'], ['doc_net_qty_change', 'num', 'h.net_qty_change']] },
      LINE: { from: `JOIN core.stock_balance_document_line l ON l.document_id = h.id ${itemJoin}`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols, ['lines', 'int', '1'], ['before_units', 'num', 'l.before_qty'], ['counted_units', 'num', 'l.target_qty'], ['units', 'num', 'l.line_qty'],
        ['unit_cost', 'num', 'l.line_cost'], ['ext_cost', 'num', 'l.line_qty * l.line_cost']] },
    },
  },
  {
    name: 'report.price_change_rows', table: 'core.price_change_document',
    comment: 'Price changes for dashboards: a HEADER row per document (line 0) and LINE rows.',
    context: [...employee, ['effective_date', 'date', 'h.effective_date'], ['reason', 'text', 'rc.code']],
    joins: ['LEFT JOIN core.reason_code rc ON rc.id = h.reason_id'],
    kinds: {
      HEADER: { from: '', row: 'h.id', line: '0', cols: [['documents', 'int', '1']] },
      LINE: { from: `JOIN core.price_change_document_line l ON l.document_id = h.id ${itemJoin} LEFT JOIN core.price_level pl ON pl.id = l.price_level_id`, row: 'l.id', line: 'l.line_no', cols: [
        ...itemCols, ['price_level', 'text', 'pl.code'], ['lines', 'int', '1'], ['old_price', 'num', 'l.line_old_price'], ['old_price_wt', 'num', 'l.line_old_price_wt'],
        ['new_price', 'num', 'l.line_new_price'], ['new_price_wt', 'num', 'l.line_new_price_wt'], ['on_hand_units', 'num', 'l.on_hand_qty'],
        ['on_hand_change_value', 'num', 'l.on_hand_qty * (l.line_new_price - l.line_old_price)']] },
    },
  },
];

// A changed document's lines are deleted and written again with new ids, so a row is known by its document and its
// place in it (each unique in core), which stay the same (M67).
const rowId = { HEADER: 'h.id', LINE: "h.id || ':L' || l.line_no", TENDER: "h.id || ':T' || t.seq", ALLOCATION: "h.id || ':L' || l.line_no || ':' || al.dest_site_id" };

const out = [`-- Generated by gen_document_rows.mjs: edit that, not this. (M51, ${new Date().toISOString().slice(0, 10)})`];
for (const v of views) {
  const head = [...common('h'), ...siteCols('s'), ...v.context];
  // Every kind-specific column, in kind order, once.
  const kindCols = [];
  for (const k of Object.values(v.kinds)) for (const c of k.cols) if (!kindCols.some(x => x[0] === c[0])) kindCols.push(c);
  const branches = Object.entries(v.kinds).map(([kind, k]) => {
    const own = new Map(k.cols.map(c => [c[0], c]));
    const sel = [
      `'${kind}'::text AS row_kind`, `${rowId[kind]}::text AS row_id`, `${k.line}::integer AS line_no`,
      ...head.map(([n, t, e]) => `${e}::${T[t]} AS ${n}`),
      ...kindCols.map(([n, t]) => own.has(n) ? `${own.get(n)[2]}::${T[t]} AS ${n}` : `NULL::${T[t]} AS ${n}`),
      'h.loaded_local::timestamp without time zone AS loaded_local',   // new columns go last: CREATE OR REPLACE can only add at the end
    ];
    return `SELECT ${sel.join(',\n       ')}\nFROM ${v.table} h\n${[...commonJoins('h'), ...v.joins].join('\n')}${k.from ? '\n' + k.from : ''}${v.where ? '\nWHERE ' + v.where : ''}`;
  });
  // Replaced where it can be: a site's own report.ud_* views may use it, and then it can't be dropped. PostgreSQL only
  // replaces a view whose old columns are all still there, in the same places, with any new ones at the end.
  const body = `WITH (security_invoker = true) AS\n${branches.join('\nUNION ALL\n')};`;
  out.push(`\nDO $do$\nBEGIN\nCREATE OR REPLACE VIEW ${v.name} ${body}\nEXCEPTION WHEN invalid_table_definition THEN\nDROP VIEW ${v.name};\nCREATE VIEW ${v.name} ${body}\nEND $do$;`);
  out.push(`COMMENT ON VIEW ${v.name} IS ${"'" + v.comment.replace(/'/g, "''") + "'"};`);
  out.push(`COMMENT ON COLUMN ${v.name}.row_id IS 'What identifies this row, and stays the same when its document changes.';`);
  out.push(`COMMENT ON COLUMN ${v.name}.loaded_local IS 'When IntuiMetra last wrote this document: it moves only when something in the document has changed.';`);
  out.push(`GRANT SELECT ON ${v.name} TO intuimetra_reader, intuimetra_author, intui_reader;`);
}
fs.writeFileSync(new URL('./document_rows.sql', import.meta.url), out.join('\n') + '\n');
console.log(`${views.length} views written to document_rows.sql`);
