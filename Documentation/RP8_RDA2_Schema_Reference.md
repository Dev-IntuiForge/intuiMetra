# Retail Pro 8 — RDA2 Schema Reference

## Provenance

Extracted directly from `RDA2.dll` (native Win32 COM DLL, PE32/x86) via its embedded COM type
library — converted to a .NET interop assembly with `TlbImp.exe` (.NET Framework 4.8 SDK tools)
and enumerated via reflection. This is not derived from documentation or guesswork; every table
name, field name, field ID, and interface signature below comes directly from the type library
RDA2.dll itself exposes.

- **DLL inspected:** `RDA2.dll`, version folder `8.7`, found at
  `C:\Repositories\riq-common-utils-etc\Dev-RPRO\V8 Custom Programming\RDA2 DLLs\8.7\RDA2.dll`.
  Other version folders exist alongside it (8.50, 8.51, 8.52, 8.6.400, 8.6.500) — the schema below
  is specific to 8.7; if an older/newer RP8 install needs to be matched exactly, re-run the same
  extraction against that version's copy (the type library is unlikely to differ much between
  these versions, but wasn't diffed here).
- **Method:** `TlbImp.exe RDA2.dll /out:RDA2Interop.dll`, then reflected the result. A handful of
  method signatures reference an external `MSXML` type library that wasn't registered on this
  machine, so those specific parameter/return types show as "(external-type, see COM signature)"
  below — this only affects a few XML-related methods (`Add2XMLNode`, `XMLDOMDocument`,
  `UpdatePreferences`, `Preferences`), not the schema itself.
- **Not covered here:** actual runtime data, or whether every one of these 732 fields is populated/
  used in a given RP8 installation — this document describes what the API *exposes*, not what any
  particular database currently contains.

## API Shape — Connection, Navigation, Records

RDA2 is a classic Btrieve-style "Area/Field" API wrapped in COM, not a SQL/relational interface.
The object model:

1. **`Rda2Server`** (COM class) → exposes `IRdaDB`.
2. **`IRdaDB.Connect(DataPath, Workstation, UserName, Password)`** opens the connection.
   `CreateTableByID(TableID)` / `CreateTableByName(Name)` returns an **`IRdaTable`**.
   `AllTableNames` (an `IRdaCollection`) lists every table name available.
3. **`IRdaTable`** is a cursor over one table's records: `Open`/`Close`, `First`/`Next`/`Prior`/
   `Last`, `Find(Value, ExactMatch)`, `NewRecord`/`PostRecord`/`EraseRecord`, `Bof`/`Eof`/`Empty`.
   Indexes are named/enumerated via `ActiveIndexID`/`ActiveIndexName`/`AllIndexNames`/`IndexCount`.
   Direct (non-sequential) access is via the `DirectAccess` property (`IRdaDirectAccess`:
   `GotoRecord(RecNo)`, `RecordCount`, `RecordNumber`). A table also carries `History`
   (`IRdaHistory`: `SetMonthYear(Month, Year)` — RP8 keeps monthly history buckets on certain
   tables, e.g. Customers).
4. **`IRdaTable.Document()`** returns the current record as an **`IRdaDocument`** — this is where
   field values actually live. **`IRdaDocument.AllFieldNames`** returns an `IRdaCollection` of every
   field name actually present on that document — this is what the existing legacy Datastore tool
   uses to build its Postgres schema dynamically at runtime (`uTableBuilder.pas`,
   `PopulateTableOutline`), rather than working from a hardcoded field list. Field names returned
   this way carry a 3-character `fld` prefix (e.g. `fldCustSID`) that the legacy tool strips before
   using them as column names (`GetRproFieldName`, `uRpro.pas`) — this is a different prefix
   convention from the `fid*` constant names in the `FieldIDs` enum catalog below (same underlying
   fields, two different naming conventions depending on whether you're looking at the compile-time
   enum or the runtime field name string). Fields are also read/written by **numeric FieldID** (the
   `FieldIDs` enum catalog below) or by name: `FieldByID(ID)` / `FieldByName(Name)` return an
   **`IRdaField`** (`Caption`, `Description`, `FieldType`, `ID`, `Name`, `Size`, `LookupList`,
   `Value`). For direct typed access without going through `IRdaField`, `IRdaDocument` has typed
   getter/setter pairs keyed by FieldID: `GetString`/`SetString`, `GetInteger`/`SetInteger`,
   `GetInt64`/`SetInt64`, `GetDouble`/`SetDouble`, `GetSubDouble`/`SetSubDouble` (a double keyed by
   a secondary sub-ID — used for the numbered multi-vendor/multi-currency field families below),
   `GetBoolean`/`SetBoolean`, `GetDateTime`/`SetDateTime`. Every getter takes an `IsNull` out-param
   — RP8 fields are nullable.
5. **Nested documents (line items):** `IRdaDocument.NestedDocByID` / `NestedDocByName` (also
   `AllNestedDocNames`) return another `IRdaDocument` scoped to a line-item collection — e.g. an
   Invoice's `IRdaDocument` exposes a nested `InvoiceItems` document. The full set of nested-table
   IDs is the `TDBNestedTables` enum below.
6. **XML interchange:** `IRdaDocument.SaveToStream()`/`LoadFromStream(stream)` and
   `XMLSchema2Dir(DirName, FullData)` — RDA2 can serialize a document (and presumably its schema)
   to XML directly, which may be a more practical bulk-extraction path than walking `FieldByID`
   for every field on every record if that's the actual migration approach FlexQuery Datastore
   takes. Worth checking the actual Datastore source (once its working tree is available — see
   note at the end) for which of these two access styles it actually uses.

## Tender / Payment Sub-API

Distinct from the document/field model above — a document has a `Tender` concept
(`IRdaTender`: `AddItem(TenderType)`, `DeleteItem(Index)`, `TenderItems` collection, `Sum`,
`Undefined`, `CreditCardIsRounded`, `RoundedUndefined`) whose items are one of several
tender-type-specific interfaces, all sharing `Amount`/`Desc`/`Info`/`TenderType`:

| Interface | Adds |
|---|---|
| `IRdaTenderItem` | (base shape only) |
| `IRdaCharge` | `DiscountDays`, `DiscountPercent`, `NetDays` |
| `IRdaCheck` | `BankNumber`, `CheckNumber`, `CustomerName`, `DateOfBirth`, `DriverLicenseNumber`, `StateCode` |
| `IRdaCreditCard` | `AuthorizationNum`, `CardNumber`, `CardType`, `ControlNum`, `ExpMonth`, `ExpYear`, `ReferenceNum` |
| `IRdaFC` (foreign currency) | `FCAmount`, `FCName` |
| `IRdaGift` | `GiftNumber`, `InitGiftNumber(Increment)` |
| `IRdaStoreCredit` | `StoreCreditID`, `InitStoreCreditID(Increment)` |
| `IRdaPayments` (installment plan) | `NumOfPayments`, `PaymentAmount`, `StartingDate` |

`TenderType` enum (12 values): `ttCash`=1, `ttCOD`=2, `ttDeposit`=3, `ttStoreCredit`=4, `ttFC`=5,
`ttCheck`=6, `ttCreditCard`=7, `ttCharge`=8, `ttPayments`=9, `ttGift`=10, `ttGiftCard`=11,
`ttDebitCard`=12.

`IRdaVouTerms` (voucher payment terms): `Date`, `Kind` (`VouPaidID`), `Split`, `SplitTotal`,
`Get_PercentDays`/`Set_PercentDays(Index, Percent, Days)`. `VouPaidID`: `vpDays`=0, `vpCOD`=1,
`vpCredit`=2, `vpReplace`=3, `vpPrepaid`=4, `vpDue`=5, `vpPays`=6, `vpEOM`=7, `vpSplit`=8.

## Tables (`TDBTables` — 17)

| ID | Table | Constant |
|----|-------|----------|
| 1 | Departments | `tblDepartments` |
| 2 | Customers | `tblCustomers` |
| 3 | Vendors | `tblVendors` |
| 4 | Items | `tblItems` |
| 5 | Invoices | `tblInvoices` |
| 6 | Purchase Orders | `tblPOs` |
| 7 | Sales Orders | `tblSOs` |
| 8 | Vouchers (former/received) | `tblFrmrVouchers` |
| 9 | Vouchers (pending) | `tblPendVouchers` |
| 10 | Vouchers (assigned) | `tblAsnVouchers` |
| 11 | Memos | `tblMemos` |
| 12 | Slips (transfer slips) | `tblSlips` |
| 13 | Sub-Location Definitions | `tblSubLocDefs` |
| 14 | Sub-Locations | `tblSubLocs` |
| 15 | Movement Notes | `tblMovNotes` |
| 16 | Movement Orders | `tblMovOrders` |
| 17 | Transfer Orders | `tblTOs` |

## Nested Tables / Line Items (`TDBNestedTables` — 11)

Reached via a parent document's `NestedDocByID`/`NestedDocByName`, not via `CreateTableByID`
directly.

| ID | Nested table | Constant |
|----|--------------|----------|
| 100 | PO Items | `ntblPOItems` |
| 101 | Invoice Items | `ntblInvoiceItems` |
| 102 | SO Items | `ntblSOItems` |
| 103 | SO Deposits | `ntblSODeposits` |
| 104 | SO History | `ntblSOHistory` |
| 105 | Voucher Items | `ntblVoucherItems` |
| 106 | Memo Items | `ntblMemoItems` |
| 107 | Slip Items | `ntblSlipItems` |
| 108 | Movement Note Items | `ntblMovNoteItems` |
| 109 | Movement Order Items | `ntblMovOrdItems` |
| 110 | TO Items | `ntblTOItems` |

## Field Catalog (`FieldIDs` — 732)

Field IDs are declared once for the whole API (not per-table), and are **not** all globally
unique — see Caveats below. ID ranges roughly cluster by table/purpose in the order RP8's authors
declared them (visible below): Item/Department fields start near 1; Customer/Vendor share a block
from ~210–298; Invoice fields sit at 350–399; PO at 400–450; a shared generic-document block
(workstation, cashier, bill-to/ship-to, totals) at 499–635, which also carries SO-specific fields
from 600–635; serial/lot tracking 650–657; Vouchers 700–742; Memos 800–845; Slips 900–947;
Transfer Orders 950–972; Sub-Locations/Movement Notes/Orders 1050–1140; multi-vendor cost/UPC/ALU
families 1141–1164; extended (4/5/6th) heading fields for PO/Store/SO/Slip/TO scattered at
1436–1954; a lone `fidSlipPackageNum` at 4000; web/fulfillment fields at 5000–5017; and a final
extended block (second tax, bill-to/ship-to UDF/Aux, VAT, misc) at 7000–7231. Field name prefixes
are the more reliable way to tell which table a field belongs to (`fidCust*`, `fidVndr*`,
`fidInvc*`, `fidPO*`, `fidSO*`, `fidVou*`, `fidMemo*`, `fidSlip*`, `fidTO*`, `fidSubLoc*`,
`fidMovNote*`/`fidMovOrd*`/`fidMO*`, `fidBillTo*`/`fidShipTo*`, `fidStyle*`, `fidInvn*`/no-prefix
= Items).

<details>
<summary>Full field list (732 entries, click to expand)</summary>

| ID | Field Name |
|----|------------|
| 1 | `fidItemNo` |
| 2 | `fidDC` |
| 3 | `fidDeptName` |
| 4 | `fidVC` |
| 5 | `fidDesc1` |
| 6 | `fidAttr` |
| 7 | `fidSIZE` |
| 8 | `fidDesc2` |
| 9 | `fidUPC` |
| 10 | `fidQTY` |
| 11 | `fidInvnPrc` |
| 12 | `fidInvnCost` |
| 13 | `fidMrgP` |
| 14 | `fidDateRcvd` |
| 15 | `fidDateSold` |
| 16 | `fidLastCost` |
| 17 | `fidFrmrPrc` |
| 18 | `fidTotO_H` |
| 19 | `fidTotO_O` |
| 20 | `fidTotRcvd` |
| 21 | `fidTotSold` |
| 22 | `fidSelQty` |
| 23 | `fidSelPrc` |
| 24 | `fidSelCost` |
| 25 | `fidSelMrgP` |
| 26 | `fidQtyO_H` |
| 27 | `fidQtyOrd` |
| 28 | `fidQtyRcvd` |
| 29 | `fidDeptName10` |
| 30 | `fidClassName10` |
| 31 | `fidSubClassName10` |
| 32 | `fidOrigPrc` |
| 33 | `fidExtPrc` |
| 34 | `fidDisc` |
| 35 | `fidQtyDue2` |
| 36 | `fidInvnCostCode` |
| 37 | `fidLastRcvdCode` |
| 38 | `fidExtCost` |
| 39 | `fidQtyOut` |
| 41 | `fidDocItmPrc` |
| 43 | `fidMrk` |
| 44 | `fidDocItmCost` |
| 45 | `fidSlipPrice` |
| 46 | `fidSlipCost` |
| 48 | `fidStation` |
| 49 | `fidTax` |
| 50 | `fidDC1` |
| 51 | `fidClass` |
| 52 | `fidSubClass` |
| 53 | `fidStore` |
| 54 | `fidTaxArea` |
| 55 | `fidMin` |
| 56 | `fidMax` |
| 57 | `fidCmpMin` |
| 58 | `fidCmpMax` |
| 59 | `fidDiff` |
| 60 | `fidPhys` |
| 61 | `fidExtOrigPrice` |
| 65 | `fidClerk` |
| 66 | `fidFDateRcvd` |
| 69 | `fidMrgD` |
| 70 | `fidMrgT` |
| 71 | `fidSelMrgD` |
| 72 | `fidSelMrgT` |
| 73 | `fidSelMupP` |
| 74 | `fidSelTaxAmt` |
| 75 | `fidInvnUDFStr` |
| 78 | `fidInvnAux0` |
| 85 | `fidInvnAux7` |
| 86 | `fidInvnFrstPrcPWT` |
| 87 | `fidInvnUDFDate` |
| 88 | `fidInvnSerialFlg` |
| 89 | `fidFCC` |
| 90 | `fidFCCType` |
| 96 | `fidKitItemType` |
| 97 | `fidMaxDisc1` |
| 98 | `fidMaxDisc2` |
| 99 | `fidMinOrdQty` |
| 100 | `fidStrSold` |
| 101 | `fidStrOrd` |
| 102 | `fidStrRcvd` |
| 104 | `fidMupP` |
| 106 | `fidDiscLvl` |
| 107 | `fidPrcLvl` |
| 109 | `fidEDIStatus` |
| 110 | `fidSOPrc` |
| 111 | `fidSOCost` |
| 112 | `fidQtySent` |
| 113 | `fidQtyDue` |
| 114 | `fidChangeCmd` |
| 115 | `fidCoeff` |
| 116 | `fidInvnPWT` |
| 117 | `fidExtPwt` |
| 118 | `fidTaxP` |
| 119 | `fidTaxAmt` |
| 120 | `fidSelPWT` |
| 121 | `fidExtTax` |
| 122 | `fidUtlPWT` |
| 123 | `fidOrigPWT` |
| 124 | `fidSelCoeff` |
| 125 | `fidVndrName` |
| 127 | `fidInvenFlag` |
| 128 | `fidFrmrPWT` |
| 129 | `fidFrmrPrcPWT` |
| 132 | `fidDocItmPWT` |
| 135 | `fidUnitsPerCase` |
| 136 | `fidQtyCas` |
| 137 | `fidSelQtyCas` |
| 138 | `fidQtyO_HCas` |
| 139 | `fidQtyOrdCas` |
| 140 | `fidQtyRcvdCas` |
| 141 | `fidQtySentCas` |
| 142 | `fidQtyDueCas` |
| 143 | `fidQtyDue2Cas` |
| 144 | `fidQtyOutCas` |
| 145 | `fidPromoPrc` |
| 146 | `fidUsrCd0` |
| 147 | `fidMinNew` |
| 148 | `fidMaxNew` |
| 149 | `fidMnMxSld` |
| 150 | `fidMnMxBeg` |
| 151 | `fidMnMxEnd` |
| 152 | `fidMnMxDys` |
| 153 | `fidMnMxYrSl` |
| 154 | `fidMinPrc` |
| 155 | `fidMinCst` |
| 156 | `fidMaxPrc` |
| 157 | `fidMaxCst` |
| 158 | `fidMnNwPrc` |
| 159 | `fidMnNwCst` |
| 160 | `fidMxNwPrc` |
| 161 | `fidMxNwCst` |
| 162 | `fidOrigTax` |
| 163 | `fidUsrCd1` |
| 164 | `fidUsrCd2` |
| 165 | `fidUsrCd3` |
| 166 | `fidALU` |
| 167 | `fidExistQty` |
| 168 | `fidAdjstQty` |
| 169 | `fidExistPrc` |
| 170 | `fidAdjstPrc` |
| 171 | `fidExistCst` |
| 172 | `fidAdjstCst` |
| 173 | `fidDateMarked` |
| 174 | `fidExistCmp` |
| 175 | `fidSchedNo` |
| 176 | `fidDateDiscon` |
| 177 | `fidFC1Prc` |
| 178 | `fidFC1PWT` |
| 179 | `fidFC1TaxAmt` |
| 180 | `fidAdjstCmp` |
| 181 | `fidCommCod` |
| 182 | `fidSPIF` |
| 183 | `fidCommAmt` |
| 184 | `fidPrtTag` |
| 185 | `fidInvnPrcPWT` |
| 186 | `fidCommitIn` |
| 187 | `fidCommitOut` |
| 188 | `fidIntransIn` |
| 189 | `fidIntransOut` |
| 190 | `fidSelDiscP` |
| 192 | `fidVndrLeadTime` |
| 193 | `fidVndrListCst` |
| 194 | `fidTradeDiscPercent` |
| 195 | `fidInvnFrstPrc` |
| 196 | `fidInvnFrstPWT` |
| 197 | `fidDesc3` |
| 198 | `fidDesc4` |
| 199 | `fidItemPicture` |
| 200 | `fidQuantityDecimals` |
| 201 | `fidAllocPttrn` |
| 202 | `fidNumberOfDecimals` |
| 203 | `fidBrandNewItem` |
| 204 | `fidStylePicture` |
| 205 | `fidItemScale` |
| 206 | `fidItemStatus` |
| 207 | `fidStyleSid` |
| 208 | `fidItemSID` |
| 209 | `fidDeptPicture` |
| 210 | `fidCustCompany` / `fidVndrCompany` |
| 211 | `fidCustTitle` / `fidVndrTitle` |
| 212 | `fidCustFName` / `fidVndrFName` |
| 213 | `fidCustLName` / `fidVndrLName` |
| 214 | `fidCustAddr1` / `fidVndrAddr1` |
| 215 | `fidCustAddr2` / `fidVndrAddr2` |
| 216 | `fidCustAddr3` / `fidVndrAddr3` |
| 217 | `fidCustZIP` / `fidVndrZIP` |
| 218 | `fidCustPhone1` / `fidVndrPhone1` |
| 219 | `fidCustPhone2` / `fidVndrPhone2` |
| 220 | `fidCustSearchPhone` / `fidVndrSearchPhone` |
| 221 | `fidCustInfo1` / `fidVndrInfo1` |
| 222 | `fidCustInfo2` / `fidVndrInfo2` |
| 223 | `fidCustSearchInfo` / `fidVndrSearchInfo` |
| 224 | `fidCustUDF0` / `fidVndrUDF0` |
| 231 | `fidCustUDF7` / `fidVndrUDF7` |
| 232 | `fidCustNotes` / `fidVndrNotes` |
| 233 | `fidVndrAccNum` |
| 234 | `fidVndrAP` |
| 235 | `fidFullName` |
| 236 | `fidCustID` |
| 237 | `fidEMail` |
| 238 | `fidCustShare` |
| 239 | `fidCustAR` |
| 240 | `fidCustAcptChks` |
| 241 | `fidCustStoreCr` |
| 242 | `fidCustCredLim` |
| 243 | `fidCustCredUsed` |
| 244 | `fidCustLastSale` |
| 245 | `fidCustSID` |
| 246 | `fidVndrPicture` |
| 247 | `fidCustomerPicture` |
| 248 | `fidCustMark1` |
| 249 | `fidCustMark2` |
| 250 | `fidCustSrchMark` |
| 251 | `fidCustDetax` |
| 252 | `fidHistPurchAmt` |
| 253 | `fidHistDiscAmt` |
| 254 | `fidHistRetAmt` |
| 255 | `fidHistSalesCount` |
| 256 | `fidHistRetCount` |
| 257 | `fidHistTotalCount` |
| 258 | `fidHistPurchItemCount` |
| 259 | `fidHistRetItemCount` |
| 260 | `fidHistAvgAmt` |
| 261 | `fidHistOrderAmt` |
| 262 | `fidHistOrderItemCount` |
| 263 | `fidHistItemSentCount` |
| 264 | `fidHistDeposit` |
| 265 | `fidHistDue` |
| 266 | `fidHistPurchCost` |
| 267 | `fidHistRetCost` |
| 268 | `fidHistVoucherCount` |
| 269 | `fidHistVoucherRetCount` |
| 270 | `fidCustInactive` |
| 271 | `fidHistAvgVoucherCost` |
| 272 | `fidHistAvgSOAmt` |
| 273 | `fidHistAvgPOAmt` |
| 274 | `fidHistItemRecvCount` |
| 275 | `fidHistTotalVoucherCount` |
| 276 | `fidHistoryRange` |
| 277 | `fidCustPromoType` |
| 280 | `fidCustAux0` |
| 291 | `fidCustAux11` |
| 292 | `fidCustDiscPercentAlwd` |
| 293 | `fidCustSysDate` |
| 294 | `fidCustMarkedForDeletion` |
| 295 | `fidCustCCNum` |
| 296 | `fidCustCCExpYear` |
| 297 | `fidCustCCExpMonth` |
| 298 | `fidCustCCExpDate` |
| 299 | `fidRefDocSID` |
| 300 | `fidRefDocNum` |
| 301 | `fidRefDocPostDt` |
| 302 | `fidReversed` |
| 303 | `fidReversal` |
| 304 | `fidKitItemQty` |
| 305 | `fidKitComponent` |
| 307 | `fidKitAllwSubst` |
| 308 | `fidKitPrintItem` |
| 309 | `fidKitPrintPrc` |
| 310 | `fidDocItmKitFlg` |
| 311 | `fidDocItmPkgItmNo` |
| 312 | `fidVAT` |
| 313 | `fidDocItmPkgOrgItmNo` |
| 350 | `fidInvcHdrNotes` |
| 354 | `fidInvcTypeMonth` |
| 371 | `fidInvcComment1` |
| 372 | `fidInvcComment2` |
| 375 | `fidInvcRoundAmt` |
| 376 | `fidInvcTotalRoundAmt` |
| 377 | `fidInvcTotalOfLineDisc` |
| 378 | `fidInvcHdrRcptStatus` |
| 379 | `fidInvcHdrRcptType` |
| 381 | `fidInvcIdx2` |
| 382 | `fidInvcIdx12` |
| 383 | `fidInvcIdx7` |
| 384 | `fidInvcIdx6` |
| 390 | `fidInvcUsr0` |
| 399 | `fidInvcUsr9` |
| 400 | `fidPONumber` |
| 401 | `fidPOType` |
| 404 | `fidPODate` |
| 405 | `fidPOStartShipDate` |
| 406 | `fidPOCancelDate` |
| 409 | `fidPOEDIDate` |
| 410 | `fidPODiscount` |
| 414 | `fidPOItmDue` |
| 417 | `fidPOLastActivityDate` |
| 420 | `fidPOTotalPrice` |
| 421 | `fidPOTotalQty` |
| 422 | `fidPOInstruction1` |
| 423 | `fidPOInstruction2` |
| 424 | `fidPOInstruction3` |
| 425 | `fidPOInstruction4` |
| 426 | `fidPOInstruction5` |
| 427 | `fidPOShipTo` |
| 429 | `fidPOBillTo` |
| 431 | `fidPOMarkedFor` |
| 433 | `fidPOEDIStatus` |
| 434 | `fidPOTotalQtyRcvd` |
| 435 | `fidPOTotalQtyDue` |
| 436 | `fidPOBillToHeading1` |
| 437 | `fidPOBillToHeading2` |
| 438 | `fidPOBillToHeading3` |
| 439 | `fidPOShipToHeading1` |
| 440 | `fidPOShipToHeading2` |
| 441 | `fidPOShipToHeading3` |
| 442 | `fidPOMarkedForHeading1` |
| 443 | `fidPOMarkedForHeading2` |
| 444 | `fidPOMarkedForHeading3` |
| 445 | `fidPOFromSONum` |
| 446 | `fidSNQty` |
| 447 | `fidPOFromSOFlag` |
| 448 | `fidPOTotalPrcTax` |
| 449 | `fidVouTotalPrice` |
| 450 | `fidVouTotalPrcTax` |
| 499 | `fidDiscPercentAccum` |
| 500 | `fidDiscPercent` |
| 501 | `fidWorkstation` |
| 502 | `fidDocTime` |
| 503 | `fidShippingEdt` |
| 504 | `fidShippingPercent` |
| 505 | `fidShipping` |
| 506 | `fidFeeType` |
| 507 | `fidFeeTaxPercent` |
| 508 | `fidFee` |
| 509 | `fidTaxOnFeeShip` |
| 510 | `fidTaxRebatePercent` |
| 511 | `fidTaxRebate` |
| 512 | `fidItemsCount` |
| 513 | `fidFeeEdt` |
| 514 | `fidShipMethod` |
| 515 | `fidHowPaid` |
| 516 | `fidVouPaid` |
| 517 | `fidCashier` |
| 518 | `fidDocDate` |
| 519 | `fidTender` |
| 520 | `fidBillToCustID` |
| 521 | `fidBillToCustComp` |
| 522 | `fidBillToCustLName` |
| 523 | `fidBillToCustFName` |
| 524 | `fidBillToCustTitle` |
| 525 | `fidBillToAddr1` |
| 526 | `fidBillToAddr2` |
| 527 | `fidBillToAddr3` |
| 528 | `fidBillToZip` |
| 529 | `fidBillToPhone1` |
| 530 | `fidBillToPhone2` |
| 531 | `fidBillToInfo1` |
| 532 | `fidBillToInfo2` |
| 533 | `fidBillToCustSID` |
| 534 | `fidBillToEMail` |
| 535 | `fidBillToTaxArea` |
| 536 | `fidBillToFullName` |
| 537 | `fidBillToSC` |
| 538 | `fidBillToChks` |
| 540 | `fidShipToCustID` |
| 541 | `fidShipToCustComp` |
| 542 | `fidShipToCustLName` |
| 543 | `fidShipToCustFName` |
| 544 | `fidShipToCustTitle` |
| 545 | `fidShipToAddr1` |
| 546 | `fidShipToAddr2` |
| 547 | `fidShipToAddr3` |
| 548 | `fidShipToZip` |
| 549 | `fidShipToPhone1` |
| 550 | `fidShipToPhone2` |
| 551 | `fidShipToInfo1` |
| 552 | `fidShipToInfo2` |
| 553 | `fidShipToCustSID` |
| 554 | `fidShipToEMail` |
| 555 | `fidShipToTaxArea` |
| 556 | `fidShipToFullName` |
| 557 | `fidBillToPicture` |
| 558 | `fidShipToPicture` |
| 559 | `fidDocCostCode` |
| 560 | `fidInvcNum` |
| 561 | `fidAmount` |
| 562 | `fidSubTotalWithoutTax` |
| 563 | `fidStoreStation` |
| 564 | `fidSubTotal` |
| 565 | `fidTotal` |
| 566 | `fidSubtotalWTax` |
| 567 | `fidItemLookup` |
| 568 | `fidDocPostDate` |
| 569 | `fidDocLastEdit` |
| 570 | `fidPrcQtyReq` |
| 571 | `fidStyleName` |
| 572 | `fidStyleShortDesc` |
| 573 | `fidStyleLongDesc` |
| 574 | `fidStyleThumbnail` |
| 575 | `fidFlag1` |
| 576 | `fidFlag2` |
| 577 | `fidFlag3` |
| 578 | `fidGL` |
| 579 | `fidAR1` |
| 580 | `fidAR2` |
| 581 | `fidAP` |
| 582 | `fidPR` |
| 583 | `fidPC` |
| 584 | `fidUnfilledPrc` |
| 585 | `fidStoreHeading1` |
| 586 | `fidStoreHeading2` |
| 587 | `fidStoreHeading3` |
| 588 | `fidArchived` |
| 590 | `fidItemModified` |
| 591 | `fidBusCon` |
| 592 | `fidMarked` |
| 593 | `fidSOTermsDetail` |
| 594 | `fidSecLvl` |
| 595 | `fidDocSID` |
| 597 | `fidTotalQty` |
| 598 | `fidTotalQtyMoved` |
| 599 | `fidTotalQtyDue` |
| 600 | `fidSONum` |
| 601 | `fidCustPONumber` |
| 602 | `fidSOTargetStore` |
| 603 | `fidSOShipFromStore` |
| 604 | `fidSOPriority` |
| 605 | `fidSOShipPartial` |
| 606 | `fidSOOrderedDate` |
| 607 | `fidSOShippedDate` |
| 608 | `fidSOCancelDate` |
| 609 | `fidSOType` |
| 610 | `fidSOComment` |
| 611 | `fidSOInstruction1` |
| 612 | `fidSOInstruction2` |
| 613 | `fidSOInstruction3` |
| 614 | `fidSOInstruction4` |
| 615 | `fidSOInstruction5` |
| 616 | `fidSONote` |
| 617 | `fidDocHeld` |
| 618 | `fidDocLocked` |
| 619 | `fidSODue` |
| 620 | `fidSORecorded` |
| 621 | `fidSOPmtDueDate` |
| 622 | `fidSOTotDueDate` |
| 623 | `fidSODepoBalance` |
| 624 | `fidSOTargetStoreHeading1` |
| 625 | `fidSOTargetStoreHeading2` |
| 626 | `fidSOTargetStoreHeading3` |
| 627 | `fidSOShipFromStoreHeading1` |
| 628 | `fidSOShipFromStoreHeading2` |
| 629 | `fidSOShipFromStoreHeading3` |
| 630 | `fidSOStNum` |
| 631 | `fidRefSONum` |
| 632 | `fidSOItmSent` |
| 633 | `fidSOItmDue` |
| 634 | `fidSOItmSentRemote` |
| 635 | `fidSOHistDocType` |
| 650 | `fidScanUPC` |
| 651 | `fidSerialNum` |
| 652 | `fidTrackingNum` |
| 653 | `fidLotNum` |
| 654 | `fidInvnLotFlg` |
| 655 | `fidLotCrtDate` |
| 656 | `fidLotModDate` |
| 657 | `fidLotExpDate` |
| 700 | `fidVouNumber` |
| 701 | `fidVouArrivalDate` |
| 702 | `fidVouPayeeCode` |
| 703 | `fidVouPayeeName` |
| 704 | `fidVouInvoiceNumber` |
| 706 | `fidVouFreight` |
| 707 | `fidVouTaxIncPrc` |
| 708 | `fidVouTaxIncAmt` |
| 709 | `fidVouTaxExcPrc` |
| 710 | `fidVouTaxExcAmt` |
| 711 | `fidVouInvoiceDate` |
| 712 | `fidVouType` |
| 713 | `fidVouStatus` |
| 714 | `fidVouCostMethod` |
| 715 | `fidVouPackageNumber` |
| 716 | `fidVouComm1` |
| 725 | `fidVouComm10` |
| 726 | `fidVouPayeeAddr1` |
| 727 | `fidVouPayeeAddr2` |
| 728 | `fidVouPayeeAddr3` |
| 729 | `fidVouPayeeZip` |
| 730 | `fidVouPayeeAcctNum` |
| 731 | `fidVouPayeeTitle` |
| 732 | `fidVouPayeeFName` |
| 733 | `fidVouItmCartonID` |
| 734 | `fidVouItmOrigQty` |
| 735 | `fidVouPayeeLName` |
| 736 | `fidVouPayeePhone1` |
| 737 | `fidVouPayeePhone2` |
| 738 | `fidVouPayeeInfo1` |
| 739 | `fidVouPayeeInfo2` |
| 741 | `fidVouAcctPCAmt` |
| 742 | `fidEftSignature` |
| 800 | `fidMemoSource` |
| 801 | `fidMemoCreatingDocNum` |
| 802 | `fidMemoType` |
| 803 | `fidMemoReason` |
| 804 | `fidMemoNum` |
| 807 | `fidMemoOldStrQty` |
| 808 | `fidMemoOldCmpQty` |
| 809 | `fidMemoAdjStrQty` |
| 810 | `fidMemoAdjCmpQty` |
| 811 | `fidMemoDifQty` |
| 812 | `fidMemoOldPrcPWT` |
| 813 | `fidMemoAdjPrcPWT` |
| 814 | `fidMemoDifPrcPWT` |
| 815 | `fidMemoOldCost` |
| 816 | `fidMemoAdjCost` |
| 817 | `fidMemoDifCost` |
| 821 | `fidMemoReversed` |
| 822 | `fidMemoCopyed` |
| 823 | `fidTransmitted` |
| 825 | `fidMemoODBCancelled` |
| 826 | `fidMemoQtyDiff` |
| 834 | `fidSODepoRvrsFlg` |
| 835 | `fidSODepoCancelled` |
| 836 | `fidMemoComm1` |
| 845 | `fidMemoComm10` |
| 900 | `fidSlipFromStore` |
| 901 | `fidSlipToStore` |
| 902 | `fidSlipConfirmation` |
| 903 | `fidSlipCarrier` |
| 904 | `fidSlipETA` |
| 905 | `fidSlipTONum` |
| 906 | `fidSlipNum` |
| 907 | `fidOutSlipNum` |
| 910 | `fidSlipFreight` |
| 912 | `fidSlipStatus` |
| 922 | `fidSlipComm1` |
| 931 | `fidSlipComm10` |
| 932 | `fidSlipToStoreHeading1` |
| 933 | `fidSlipToStoreHeading2` |
| 934 | `fidSlipToStoreHeading3` |
| 936 | `fidSlipCopied` |
| 938 | `fidSlipODBCancelled` |
| 939 | `fidSlipType` |
| 940 | `fidSlipCompStore` |
| 941 | `fidSlipCompStoreDesc` |
| 942 | `fidSlipDaysInTransit` |
| 943 | `fidSlipTargetUpdated` |
| 944 | `fidSlipTransferCompleted` |
| 945 | `fidSlipResolvedBy` |
| 946 | `fidSlipResolutionMethod` |
| 947 | `fidSlipResolutionTime` |
| 950 | `fidTONumber` |
| 951 | `fidTOTransferFrom` |
| 952 | `fidTOFromHeading1` |
| 953 | `fidTOFromHeading2` |
| 954 | `fidTOFromHeading3` |
| 955 | `fidTONotes1` |
| 956 | `fidTONotes2` |
| 957 | `fidTODate` |
| 958 | `fidTOActivateOn` |
| 959 | `fidTOLastActivity` |
| 960 | `fidTOIncomplete` |
| 961 | `fidTOAssigned` |
| 962 | `fidTODone` |
| 963 | `fidTORemaining` |
| 970 | `fidTOItmTotalQty` |
| 971 | `fidTOItmTotalQtySent` |
| 972 | `fidTOItmTotalQtyDue` |
| 1050 | `fidSubLocID` |
| 1051 | `fidSubLocName` |
| 1052 | `fidSubLocSuspended` |
| 1053 | `fidSubLocFrom` |
| 1054 | `fidSubLocTo` |
| 1055 | `fidSubLocFromName` |
| 1056 | `fidSubLocToName` |
| 1057 | `fidMovNoteNumber` |
| 1058 | `fidMovDocItmRefNote` |
| 1059 | `fidMovNoteRefDoc` |
| 1060 | `fidMovNoteRefDocDate` |
| 1061 | `fidMovNoteRefDocType` |
| 1063 | `fidMovDocComment` |
| 1065 | `fidMovNoteReversed` |
| 1066 | `fidODSExported` |
| 1067 | `fidBridgeExported` |
| 1068 | `fidCMSExported` |
| 1069 | `fidMovDocUDF1` |
| 1072 | `fidMovDocUDF4` |
| 1073 | `fidMovDocUDFDate` |
| 1074 | `fidSubLocAssStore` |
| 1075 | `fidSubLocAssDCS` |
| 1076 | `fidSubLocSID` |
| 1077 | `fidMovNoteAcknowledged` |
| 1078 | `fidMovNoteType` |
| 1079 | `fidShipmentNum` |
| 1080 | `fidMovDocCartonNum` |
| 1081 | `fidMONumber` |
| 1082 | `fidMOPriority` |
| 1083 | `fidMORemoteFlfl` |
| 1084 | `fidMOMovementDate` |
| 1085 | `fidSubLocQty` |
| 1086 | `fidMovDocItmAckQty` |
| 1087 | `fidMovNoteAckClerk` |
| 1088 | `fidMovNoteAckDateTime` |
| 1089 | `fidSubLocDefault` |
| 1090 | `fidSubLocDefType` |
| 1091 | `fidSubLocSeg1` |
| 1092 | `fidSubLocSeg2` |
| 1093 | `fidSubLocSeg3` |
| 1094 | `fidSubLocSingleItem` |
| 1095 | `fidMovNoteCrtSeqNum` |
| 1096 | `fidMovNoteCrtSeqCnt` |
| 1097 | `fidCommitted` |
| 1098 | `fidMovNoteSource` |
| 1099 | `fidNonInventory` |
| 1100 | `fidMkDnPrc` |
| 1101 | `fidMkDnPWT` |
| 1102 | `fidMkDn` |
| 1103 | `fidMkDnPercent` |
| 1104 | `fidMkDnMrgPercent` |
| 1105 | `fidMkDnMrg` |
| 1106 | `fidMkDnMupPercent` |
| 1107 | `fidMkDnMrgWTax` |
| 1108 | `fidMkDnCoef` |
| 1109 | `fidMkDnTax` |
| 1110 | `fidFC1Total` |
| 1111 | `fidPhysicalQty` |
| 1112 | `fidDifferenceQty` |
| 1120 | `fidRoundDiscPrc` |
| 1121 | `fidOrigStoreStation` |
| 1122 | `fidAudited` |
| 1123 | `fidSaleDiscPercent` |
| 1124 | `fidSaleDisc` |
| 1126 | `fidUsrDscPrc` |
| 1127 | `fidDefSubLoc` |
| 1128 | `fidMovNoteShipNum` |
| 1129 | `fidWSSeqNo` |
| 1130 | `fidSeqNum` |
| 1131 | `fidDataOrigin` |
| 1132 | `fidChargeDueDate` |
| 1133 | `fidQBListID` |
| 1135 | `fidVndrInvcTotal` |
| 1136 | `fidVchrTotals` |
| 1137 | `fidReviewedBy` |
| 1138 | `fidReviewedDT` |
| 1139 | `fidApprovedBy` |
| 1140 | `fidApprovedDT` |
| 1141 | `fidVC2` |
| 1146 | `fidVC7` |
| 1147 | `fidOrdCost2` |
| 1152 | `fidOrdCost7` |
| 1153 | `fidUPC2` |
| 1158 | `fidUPC7` |
| 1159 | `fidALU2` |
| 1164 | `fidALU7` |
| 1436 | `fidPOBillToHeading4` |
| 1437 | `fidPOBillToHeading5` |
| 1438 | `fidPOBillToHeading6` |
| 1439 | `fidPOShipToHeading4` |
| 1440 | `fidPOShipToHeading5` |
| 1441 | `fidPOShipToHeading6` |
| 1442 | `fidPOMarkedForHeading4` |
| 1443 | `fidPOMarkedForHeading5` |
| 1444 | `fidPOMarkedForHeading6` |
| 1585 | `fidStoreHeading4` |
| 1586 | `fidStoreHeading5` |
| 1587 | `fidStoreHeading6` |
| 1624 | `fidSOTargetStoreHeading4` |
| 1625 | `fidSOTargetStoreHeading5` |
| 1626 | `fidSOTargetStoreHeading6` |
| 1627 | `fidSOShipFromStoreHeading4` |
| 1628 | `fidSOShipFromStoreHeading5` |
| 1629 | `fidSOShipFromStoreHeading6` |
| 1932 | `fidSlipToStoreHeading4` |
| 1933 | `fidSlipToStoreHeading5` |
| 1934 | `fidSlipToStoreHeading6` |
| 1952 | `fidTOFromHeading4` |
| 1953 | `fidTOFromHeading5` |
| 1954 | `fidTOFromHeading6` |
| 4000 | `fidSlipPackageNum` |
| 5000 | `fidShipByWeight` |
| 5001 | `fidShipAmount` |
| 5002 | `fidShipWeight` |
| 5003 | `fidHandAmount` |
| 5004 | `fidOversize` |
| 5005 | `fidProdAvail` |
| 5006 | `fidQtySource` |
| 5007 | `fidAvailDate` |
| 5008 | `fidDisplay` |
| 5009 | `fidAvailThreshold` |
| 5010 | `fidInStockMsg` |
| 5011 | `fidOutStockMsg` |
| 5012 | `fidShipProvider` |
| 5013 | `fidShipType` |
| 5014 | `fidShipUnit` |
| 5015 | `fidAvailAtStore` |
| 5016 | `fidVendorFulfill` |
| 5017 | `fidExcludeFromWeb` |
| 7000 | `fidTax2Prc` |
| 7001 | `fidTax2Amt` |
| 7002 | `fidAltTax1` |
| 7003 | `fidTotalTaxAmt` |
| 7004 | `fidAltTax2` |
| 7005 | `fidTaxArea2` |
| 7006 | `fidExtTax2` |
| 7007 | `fidExtTotalTax` |
| 7100 | `fidBillToAux0` |
| 7111 | `fidBillToAux11` |
| 7113 | `fidBillToUDF0` |
| 7120 | `fidBillToUDF7` |
| 7200 | `fidShipToAux0` |
| 7211 | `fidShipToAux11` |
| 7213 | `fidShipToUDF0` |
| 7220 | `fidShipToUDF7` |
| 7221 | `fidObligated` |
| 7222 | `fidPureDCS` |
| 7223 | `fidItemDetaxFlag` |
| 7224 | `fidItemDetaxTaxP` |
| 7225 | `fidItemDetaxTaxA` |
| 7226 | `fidItemDetaxPWT` |
| 7227 | `fidDocVAT` |
| 7228 | `fidCustCCNumUnmasked` |
| 7229 | `fidPkgKitItem` |
| 7230 | `fidInvcItemPromo` |
| 7231 | `fidPfDgci4DigHash` |

</details>

## Supporting Enums

**`FieldTypes`** (used as `IRdaField.FieldType`'s value): `ftpstring`=1, `ftpinteger`=2,
`ftpdouble`=3, `ftpdate`=4, `ftpboolean`=5, `ftpenum`=6.

**`IndexIDs`** — **not globally unique, per-table only** (e.g. `idxVndrCode`, `idxPOrdNumber`,
`idxDeptsName`, `idxTOrdNumber`, `idxSOrdStoreStaNumber`, and `idxDeptsDC` are *all* = 1). These
only make sense in combination with which table's `IRdaTable` you're already on — don't treat an
`IndexIDs` value as meaningful on its own the way a `FieldIDs`/`TDBTables` value mostly is.

## Caveats

1. **17 field IDs are shared between Customer and Vendor field names** — same numeric ID, two
   different constant names, because Customers and Vendors share the same underlying
   contact-detail field block:

   | ID | Customer name | Vendor name |
   |----|---------------|-------------|
   | 210 | `fidCustCompany` | `fidVndrCompany` |
   | 211 | `fidCustTitle` | `fidVndrTitle` |
   | 212 | `fidCustFName` | `fidVndrFName` |
   | 213 | `fidCustLName` | `fidVndrLName` |
   | 214 | `fidCustAddr1` | `fidVndrAddr1` |
   | 215 | `fidCustAddr2` | `fidVndrAddr2` |
   | 216 | `fidCustAddr3` | `fidVndrAddr3` |
   | 217 | `fidCustZIP` | `fidVndrZIP` |
   | 218 | `fidCustPhone1` | `fidVndrPhone1` |
   | 219 | `fidCustPhone2` | `fidVndrPhone2` |
   | 220 | `fidCustSearchPhone` | `fidVndrSearchPhone` |
   | 221 | `fidCustInfo1` | `fidVndrInfo1` |
   | 222 | `fidCustInfo2` | `fidVndrInfo2` |
   | 223 | `fidCustSearchInfo` | `fidVndrSearchInfo` |
   | 224 | `fidCustUDF0` | `fidVndrUDF0` |
   | 231 | `fidCustUDF7` | `fidVndrUDF7` |
   | 232 | `fidCustNotes` | `fidVndrNotes` |

   Which name to use when reading/writing is purely which table (`tblCustomers` vs `tblVendors`)
   you currently have open — the wire value (the numeric ID passed to `GetString`/`SetString`
   etc.) is identical either way.
2. **Field IDs aren't dense** — there are large gaps (e.g. nothing between 40 and 41, or between
   657 and 700). This is normal for this style of schema (room left for future fields) — don't
   assume a gap means something was removed or that the list here is incomplete.
3. **`IndexIDs` values are reused across tables** (see above) — always pair an `IndexIDs` value
   with the specific table it was read in the context of.
4. This document describes the **API surface**, not a live data dictionary — it doesn't tell you
   which fields a *specific* RP8 installation actually populates, nor field lengths beyond what
   `IRdaField.Size` would report at runtime (not captured here since it requires a live connection,
   not just the type library).

## Note on `FlexQuery Datastore`

`C:\Repositories\FlexQuery Datastore` (the repo you referenced) currently has no working tree on
this machine — only `.git` metadata and a `.gitignore` are present; `git status`/`git log` both
fail with "not a git repository" despite `.git` existing, and `refs/heads` is empty (only a
`refs/remotes/origin/master` entry in `packed-refs`). The actual source likely needs to be
re-cloned or the working tree otherwise restored before this document can be cross-checked against
what that project's own code actually does with these tables/fields. `FQDMA` (Data Migration
Agent, a separate, fully-checked-out repo at `C:\Repositories\FQDMA`) doesn't reference RDA2 at
all, so it's evidently not the same code path — worth confirming which repo is the real
RP8-via-RDA2-to-Postgres project if `FlexQuery Datastore` turns out not to be recoverable.
