-- Brings core tables made before D84-D86 up to date: received transfers and ASN links, which document_rows.sql reads.
-- Run as postgres, before document_rows.sql. Safe to run again; a database made from the current schema already has them.
BEGIN;
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS slip_flag boolean NOT NULL DEFAULT false;
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS transfer_document_id core.id_t REFERENCES core.transfer_document;
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS asn_no core.code_t;
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS asn_document_id core.id_t REFERENCES core.order_document;
CREATE INDEX IF NOT EXISTS ix_receipt_document_transfer ON core.receipt_document (transfer_document_id) WHERE transfer_document_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_receipt_document_asn ON core.receipt_document (asn_document_id) WHERE asn_document_id IS NOT NULL;
ALTER TABLE core.transfer_document ADD COLUMN IF NOT EXISTS in_stock_date date;
ALTER TABLE core.transfer_document_line ADD COLUMN IF NOT EXISTS received_qty core.qty_t;
COMMIT;
