unit RDA2_TLB;

// ************************************************************************ //
// WARNING                                                                    
// -------                                                                    
// The types declared in this file were generated from data read from a       
// Type Library. If this type library is explicitly or indirectly (via        
// another type library referring to this type library) re-imported, or the   
// 'Refresh' command of the Type Library Editor activated while editing the   
// Type Library, the contents of this file will be regenerated and all        
// manual modifications will be lost.                                         
// ************************************************************************ //

// PASTLWTR : 1.2
// File generated on 12/01/2009 4:40:52 p.m. from Type Library described below.

// ************************************************************************  //
// Type Lib: C:\Retail\Rpro\RDA2.dll (1)
// LIBID: {0B8C8E4F-ECAB-482B-BDF7-665F3919A853}
// LCID: 0
// Helpfile: 
// HelpString: RDA2 Library
// DepndLst: 
//   (1) v2.0 stdole, (C:\WINDOWS\system32\stdole2.tlb)
//   (2) v2.0 MSXML, (C:\WINDOWS\system32\msxml.dll)
// Parent TypeLibrary:
//   (0) v1.0 EftGift, (I:\Eftpos integration\V2-traNZit\source\V8\Gift Card\1.0\EftGift.tlb)
// ************************************************************************ //
{$TYPEDADDRESS OFF} // Unit must be compiled without type-checked pointers. 
{$WARN SYMBOL_PLATFORM OFF}
{$WRITEABLECONST ON}
{$VARPROPSETTER ON}
interface

uses Windows, ActiveX, Classes, Graphics, MSXML_TLB, OleServer, StdVCL, Variants;
  


// *********************************************************************//
// GUIDS declared in the TypeLibrary. Following prefixes are used:        
//   Type Libraries     : LIBID_xxxx                                      
//   CoClasses          : CLASS_xxxx                                      
//   DISPInterfaces     : DIID_xxxx                                       
//   Non-DISP interfaces: IID_xxxx                                        
// *********************************************************************//
const
  // TypeLibrary Major and minor versions
  RDA2MajorVersion = 1;
  RDA2MinorVersion = 0;

  LIBID_RDA2: TGUID = '{0B8C8E4F-ECAB-482B-BDF7-665F3919A853}';

  IID_IRdaField: TGUID = '{964CD0F5-F6BF-11D2-B5D1-00C04F689549}';
  IID_IRdaDocument: TGUID = '{964CD0F9-F6BF-11D2-B5D1-00C04F689549}';
  IID_IRdaTable: TGUID = '{964CD0FF-F6BF-11D2-B5D1-00C04F689549}';
  IID_IRdaDirectAccess: TGUID = '{964CD106-F6BF-11D2-B5D1-00C04F689549}';
  IID_IRdaDB: TGUID = '{964CD10E-F6BF-11D2-B5D1-00C04F689549}';
  CLASS_Rda2Server: TGUID = '{FF217C33-5EED-482A-B233-E11CBEE0D4A7}';
  IID_IRdaHistory: TGUID = '{8922D311-4C22-11D3-BE06-00A0C9A79FF0}';
  IID_IRdaInventory: TGUID = '{14930A21-51B7-11D3-BE10-00A0C9A79FF0}';
  IID_IRdaVouTerms: TGUID = '{E3282BB4-B4A6-11D3-BE9A-00A0C9A79FF0}';
  IID_IRdaSO: TGUID = '{72EE69B6-3B71-412D-B70B-A764F5364D73}';
  IID_IRdaCollection: TGUID = '{E3206693-419E-464B-AEA6-2FB78E080C27}';
  IID_IRdaTender: TGUID = '{1C30A1A6-5BD3-4888-B067-0FF543DD6ACF}';
  IID_IRdaTenderItem: TGUID = '{577CC94E-ADB9-4BCC-ACFA-FEBA5513A911}';
  IID_IRdaStoreCredit: TGUID = '{EEC3D839-D41C-4F80-A8AA-0FA61C34AAD1}';
  IID_IRdaFC: TGUID = '{C0C6922C-27A6-4D68-8599-F9094079B982}';
  IID_IRdaCheck: TGUID = '{70D47F88-F986-4F8C-8437-342AE60CBDAD}';
  IID_IRdaCreditCard: TGUID = '{08015E16-453E-459E-832D-3DF4C1855EE7}';
  IID_IRdaCharge: TGUID = '{BC2DA74F-4D0F-47E7-8872-FCFF3B8EA50C}';
  IID_IRdaPayments: TGUID = '{2D6C1E54-2CDD-438D-B754-FEB805A65B77}';
  IID_IRdaGift: TGUID = '{058DB337-D8A0-4308-B720-973F113D089B}';
  IID_IRdaSubLocs: TGUID = '{0A959019-0EB6-47CE-88AA-436C84191FB2}';

// *********************************************************************//
// Declaration of Enumerations defined in Type Library                    
// *********************************************************************//
// Constants for enum TDBTables
type
  TDBTables = TOleEnum;
const
  tblDepartments = $00000001;
  tblCustomers = $00000002;
  tblVendors = $00000003;
  tblItems = $00000004;
  tblInvoices = $00000005;
  tblPOs = $00000006;
  tblSOs = $00000007;
  tblFrmrVouchers = $00000008;
  tblPendVouchers = $00000009;
  tblAsnVouchers = $0000000A;
  tblMemos = $0000000B;
  tblSlips = $0000000C;
  tblSubLocDefs = $0000000D;
  tblSubLocs = $0000000E;
  tblMovNotes = $0000000F;
  tblMovOrders = $00000010;
  tblTOs = $00000011;

// Constants for enum TDBNestedTables
type
  TDBNestedTables = TOleEnum;
const
  ntblPOItems = $00000064;
  ntblInvoiceItems = $00000065;
  ntblSOItems = $00000066;
  ntblSODeposits = $00000067;
  ntblSOHistory = $00000068;
  ntblVoucherItems = $00000069;
  ntblMemoItems = $0000006A;
  ntblSlipItems = $0000006B;
  ntblMovNoteItems = $0000006C;
  ntblMovOrdItems = $0000006D;
  ntblTOItems = $0000006E;

// Constants for enum FieldIDs
type
  FieldIDs = TOleEnum;
const
  fidItemNo = $00000001;
  fidDC = $00000002;
  fidDC1 = $00000032;
  fidClass = $00000033;
  fidSubClass = $00000034;
  fidDeptName = $00000003;
  fidVC = $00000004;
  fidDesc1 = $00000005;
  fidDesc2 = $00000008;
  fidAttr = $00000006;
  fidSIZE = $00000007;
  fidUPC = $00000009;
  fidQTY = $0000000A;
  fidInvnPrc = $0000000B;
  fidInvnCost = $0000000C;
  fidDateRcvd = $0000000E;
  fidDateSold = $0000000F;
  fidFDateRcvd = $00000042;
  fidDateMarked = $000000AD;
  fidDateDiscon = $000000B0;
  fidLastCost = $00000010;
  fidFrmrPrc = $00000011;
  fidTotO_H = $00000012;
  fidTotO_O = $00000013;
  fidTotRcvd = $00000014;
  fidTotSold = $00000015;
  fidSelQty = $00000016;
  fidSelPrc = $00000017;
  fidSelCost = $00000018;
  fidSelMrgP = $00000019;
  fidSelMrgD = $00000047;
  fidSelMrgT = $00000048;
  fidSelMupP = $00000049;
  fidSelTaxAmt = $0000004A;
  fidSelPWT = $00000078;
  fidSelQtyCas = $00000089;
  fidQtyO_H = $0000001A;
  fidQtyOrd = $0000001B;
  fidQtyRcvd = $0000001C;
  fidDocItmPrc = $00000029;
  fidDocItmCost = $0000002C;
  fidDocItmPWT = $00000084;
  fidOrigPrc = $00000020;
  fidExtPrc = $00000021;
  fidDisc = $00000022;
  fidDiscLvl = $0000006A;
  fidDiscPercent = $000001F4;
  fidQtyDue2 = $00000023;
  fidExtCost = $00000026;
  fidQtyOut = $00000027;
  fidMrk = $0000002B;
  fidTax = $00000031;
  fidTaxP = $00000076;
  fidTaxAmt = $00000077;
  fidTaxArea = $00000036;
  fidStore = $00000035;
  fidStoreStation = $00000233;
  fidMin = $00000037;
  fidMax = $00000038;
  fidMrgP = $0000000D;
  fidMupP = $00000068;
  fidMrgD = $00000045;
  fidMrgT = $00000046;
  fidDiff = $0000003B;
  fidPhys = $0000003C;
  fidClerk = $00000041;
  fidStrSold = $00000064;
  fidStrOrd = $00000065;
  fidStrRcvd = $00000066;
  fidPrcLvl = $0000006B;
  fidEDIStatus = $0000006D;
  fidSOPrc = $0000006E;
  fidSOCost = $0000006F;
  fidQtySent = $00000070;
  fidQtyDue = $00000071;
  fidChangeCmd = $00000072;
  fidCoeff = $00000073;
  fidInvnPWT = $00000074;
  fidExtPwt = $00000075;
  fidUtlPWT = $0000007A;
  fidOrigPWT = $0000007B;
  fidSelCoeff = $0000007C;
  fidVndrName = $0000007D;
  fidFrmrPWT = $00000080;
  fidUnitsPerCase = $00000087;
  fidQtyCas = $00000088;
  fidQtyO_HCas = $0000008A;
  fidQtyOrdCas = $0000008B;
  fidQtyRcvdCas = $0000008C;
  fidQtySentCas = $0000008D;
  fidQtyDueCas = $0000008E;
  fidQtyDue2Cas = $0000008F;
  fidQtyOutCas = $00000090;
  fidPromoPrc = $00000091;
  fidUsrCd0 = $00000092;
  fidUsrCd1 = $000000A3;
  fidUsrCd2 = $000000A4;
  fidUsrCd3 = $000000A5;
  fidMinNew = $00000093;
  fidMaxNew = $00000094;
  fidMnMxSld = $00000095;
  fidMnMxBeg = $00000096;
  fidMnMxEnd = $00000097;
  fidMnMxDys = $00000098;
  fidMnMxYrSl = $00000099;
  fidMinPrc = $0000009A;
  fidMinCst = $0000009B;
  fidMaxPrc = $0000009C;
  fidMaxCst = $0000009D;
  fidMnNwPrc = $0000009E;
  fidMnNwCst = $0000009F;
  fidMxNwPrc = $000000A0;
  fidMxNwCst = $000000A1;
  fidOrigTax = $000000A2;
  fidALU = $000000A6;
  fidExistQty = $000000A7;
  fidAdjstQty = $000000A8;
  fidExistPrc = $000000A9;
  fidAdjstPrc = $000000AA;
  fidExistCst = $000000AB;
  fidAdjstCst = $000000AC;
  fidExistCmp = $000000AE;
  fidSchedNo = $000000AF;
  fidAdjstCmp = $000000B4;
  fidCommCod = $000000B5;
  fidSPIF = $000000B6;
  fidCommAmt = $000000B7;
  fidPrtTag = $000000B8;
  fidVndrCompany = $000000D2;
  fidVndrTitle = $000000D3;
  fidVndrFName = $000000D4;
  fidVndrLName = $000000D5;
  fidVndrAddr1 = $000000D6;
  fidVndrAddr2 = $000000D7;
  fidVndrAddr3 = $000000D8;
  fidVndrZIP = $000000D9;
  fidVndrPhone1 = $000000DA;
  fidVndrPhone2 = $000000DB;
  fidVndrSearchPhone = $000000DC;
  fidVndrInfo1 = $000000DD;
  fidVndrInfo2 = $000000DE;
  fidVndrSearchInfo = $000000DF;
  fidVndrUDF0 = $000000E0;
  fidVndrUDF7 = $000000E7;
  fidVndrNotes = $000000E8;
  fidVndrAccNum = $000000E9;
  fidVndrAP = $000000EA;
  fidCustCompany = $000000D2;
  fidCustTitle = $000000D3;
  fidCustFName = $000000D4;
  fidCustLName = $000000D5;
  fidCustAddr1 = $000000D6;
  fidCustAddr2 = $000000D7;
  fidCustAddr3 = $000000D8;
  fidCustZIP = $000000D9;
  fidCustPhone1 = $000000DA;
  fidCustPhone2 = $000000DB;
  fidCustSearchPhone = $000000DC;
  fidCustInfo1 = $000000DD;
  fidCustInfo2 = $000000DE;
  fidCustSearchInfo = $000000DF;
  fidCustUDF0 = $000000E0;
  fidCustUDF7 = $000000E7;
  fidCustNotes = $000000E8;
  fidCustID = $000000EC;
  fidCustShare = $000000EE;
  fidCustAR = $000000EF;
  fidCustAcptChks = $000000F0;
  fidCustStoreCr = $000000F1;
  fidCustCredLim = $000000F2;
  fidCustCredUsed = $000000F3;
  fidCustLastSale = $000000F4;
  fidCustSID = $000000F5;
  fidQuantityDecimals = $000000C8;
  fidAllocPttrn = $000000C9;
  fidNumberOfDecimals = $000000CA;
  fidBrandNewItem = $000000CB;
  fidStylePicture = $000000CC;
  fidItemScale = $000000CD;
  fidItemStatus = $000000CE;
  fidStyleSid = $000000CF;
  fidDocTime = $000001F6;
  fidBillToSC = $00000219;
  fidBillToChks = $0000021A;
  fidInvcHdrNotes = $0000015E;
  fidInvcTypeMonth = $00000162;
  fidInvcComment1 = $00000173;
  fidInvcComment2 = $00000174;
  fidInvcRoundAmt = $00000177;
  fidInvcTotalRoundAmt = $00000178;
  fidInvcTotalOfLineDisc = $00000179;
  fidInvcHdrRcptStatus = $0000017A;
  fidInvcHdrRcptType = $0000017B;
  fidPONumber = $00000190;
  fidPODate = $00000194;
  fidPOStartShipDate = $00000195;
  fidPOCancelDate = $00000196;
  fidPOEDIDate = $00000199;
  fidPODiscount = $0000019A;
  fidPOLastActivityDate = $000001A1;
  fidPOTotalPrice = $000001A4;
  fidPOTotalQty = $000001A5;
  fidPOItmDue = $0000019E;
  fidSONum = $00000258;
  fidCustPONumber = $00000259;
  fidSOTargetStore = $0000025A;
  fidSOShipFromStore = $0000025B;
  fidSOPriority = $0000025C;
  fidSOShipPartial = $0000025D;
  fidSOOrderedDate = $0000025E;
  fidSOShippedDate = $0000025F;
  fidSOCancelDate = $00000260;
  fidSOItmSent = $00000278;
  fidSOItmDue = $00000279;
  fidVouNumber = $000002BC;
  fidVouArrivalDate = $000002BD;
  fidVouPayeeCode = $000002BE;
  fidVouPayeeName = $000002BF;
  fidVouInvoiceNumber = $000002C0;
  fidVouFreight = $000002C2;
  fidVouTaxIncPrc = $000002C3;
  fidVouTaxIncAmt = $000002C4;
  fidVouTaxExcPrc = $000002C5;
  fidVouTaxExcAmt = $000002C6;
  fidVouInvoiceDate = $000002C7;
  fidVouItmCartonID = $000002DD;
  fidShippingPercent = $000001F8;
  fidShipping = $000001F9;
  fidFeeType = $000001FA;
  fidFeeTaxPercent = $000001FB;
  fidFee = $000001FC;
  fidTaxOnFeeShip = $000001FD;
  fidTaxRebatePercent = $000001FE;
  fidTaxRebate = $000001FF;
  fidItemsCount = $00000200;
  fidShipMethod = $00000202;
  fidHowPaid = $00000203;
  fidVouPaid = $00000204;
  fidCashier = $00000205;
  fidDocDate = $00000206;
  fidTender = $00000207;
  fidInvcNum = $00000230;
  fidAmount = $00000231;
  fidSubTotal = $00000234;
  fidTotal = $00000235;
  fidItemPicture = $000000C7;
  fidItemLookup = $00000237;
  fidBillToCustID = $00000208;
  fidBillToCustComp = $00000209;
  fidBillToCustLName = $0000020A;
  fidBillToCustFName = $0000020B;
  fidBillToCustTitle = $0000020C;
  fidBillToAddr1 = $0000020D;
  fidBillToAddr2 = $0000020E;
  fidBillToAddr3 = $0000020F;
  fidBillToZip = $00000210;
  fidBillToPhone1 = $00000211;
  fidBillToPhone2 = $00000212;
  fidBillToInfo1 = $00000213;
  fidBillToInfo2 = $00000214;
  fidBillToCustSID = $00000215;
  fidBillToTaxArea = $00000217;
  fidBillToFullName = $00000218;
  fidShipToCustID = $0000021C;
  fidShipToCustComp = $0000021D;
  fidShipToCustLName = $0000021E;
  fidShipToCustFName = $0000021F;
  fidShipToCustTitle = $00000220;
  fidShipToAddr1 = $00000221;
  fidShipToAddr2 = $00000222;
  fidShipToAddr3 = $00000223;
  fidShipToZip = $00000224;
  fidShipToPhone1 = $00000225;
  fidShipToPhone2 = $00000226;
  fidShipToInfo1 = $00000227;
  fidShipToInfo2 = $00000228;
  fidShipToCustSID = $00000229;
  fidShipToTaxArea = $0000022B;
  fidShipToFullName = $0000022C;
  fidItemSID = $000000D0;
  fidInvnPrcPWT = $000000B9;
  fidWorkstation = $000001F5;
  fidMemoSource = $00000320;
  fidMemoCreatingDocNum = $00000321;
  fidMemoType = $00000322;
  fidMemoReason = $00000323;
  fidMemoNum = $00000324;
  fidDocPostDate = $00000238;
  fidDocLastEdit = $00000239;
  fidMemoOldStrQty = $00000327;
  fidMemoOldCmpQty = $00000328;
  fidMemoAdjStrQty = $00000329;
  fidMemoAdjCmpQty = $0000032A;
  fidMemoDifQty = $0000032B;
  fidMemoOldPrcPWT = $0000032C;
  fidMemoAdjPrcPWT = $0000032D;
  fidMemoDifPrcPWT = $0000032E;
  fidMemoOldCost = $0000032F;
  fidMemoAdjCost = $00000330;
  fidMemoDifCost = $00000331;
  fidSlipFromStore = $00000384;
  fidSlipToStore = $00000385;
  fidSlipConfirmation = $00000386;
  fidSlipCarrier = $00000387;
  fidSlipETA = $00000388;
  fidSlipTONum = $00000389;
  fidSlipNum = $0000038A;
  fidOutSlipNum = $0000038B;
  fidSlipFreight = $0000038E;
  fidSOType = $00000261;
  fidPrcQtyReq = $0000023A;
  fidCommitIn = $000000BA;
  fidCommitOut = $000000BB;
  fidIntransIn = $000000BC;
  fidIntransOut = $000000BD;
  fidVouType = $000002C8;
  fidVouStatus = $000002C9;
  fidSlipStatus = $00000390;
  fidSODepoCancelled = $00000343;
  fidStyleName = $0000023B;
  fidStyleShortDesc = $0000023C;
  fidStyleLongDesc = $0000023D;
  fidStyleThumbnail = $0000023E;
  fidBillToPicture = $0000022D;
  fidShipToPicture = $0000022E;
  fidDeptPicture = $000000D1;
  fidVndrPicture = $000000F6;
  fidCustomerPicture = $000000F7;
  fidFlag1 = $0000023F;
  fidFlag2 = $00000240;
  fidFlag3 = $00000241;
  fidInvenFlag = $0000007F;
  fidSOComment = $00000262;
  fidSOInstruction1 = $00000263;
  fidSOInstruction2 = $00000264;
  fidSOInstruction3 = $00000265;
  fidSOInstruction4 = $00000266;
  fidSOInstruction5 = $00000267;
  fidSONote = $00000268;
  fidDocHeld = $00000269;
  fidDocLocked = $0000026A;
  fidPOInstruction1 = $000001A6;
  fidPOInstruction2 = $000001A7;
  fidPOInstruction3 = $000001A8;
  fidPOInstruction4 = $000001A9;
  fidPOInstruction5 = $000001AA;
  fidFC1Prc = $000000B1;
  fidFC1PWT = $000000B2;
  fidFC1TaxAmt = $000000B3;
  fidSODue = $0000026B;
  fidVouCostMethod = $000002CA;
  fidVouItmOrigQty = $000002DE;
  fidGL = $00000242;
  fidAR1 = $00000243;
  fidAR2 = $00000244;
  fidAP = $00000245;
  fidPR = $00000246;
  fidPC = $00000247;
  fidInvcIdx2 = $0000017D;
  fidInvcIdx12 = $0000017E;
  fidCustMark1 = $000000F8;
  fidCustMark2 = $000000F9;
  fidCustSrchMark = $000000FA;
  fidMemoReversed = $00000335;
  fidMemoCopyed = $00000336;
  fidTransmitted = $00000337;
  fidMemoODBCancelled = $00000339;
  fidMemoQtyDiff = $0000033A;
  fidItemModified = $0000024E;
  fidCustDetax = $000000FB;
  fidSelDiscP = $000000BE;
  fidShippingEdt = $000001F7;
  fidFeeEdt = $00000201;
  fidDiscPercentAccum = $000001F3;
  fidUnfilledPrc = $00000248;
  fidSORecorded = $0000026C;
  fidBusCon = $0000024F;
  fidSOPmtDueDate = $0000026D;
  fidSOTotDueDate = $0000026E;
  fidPOType = $00000191;
  fidPOShipTo = $000001AB;
  fidPOBillTo = $000001AD;
  fidPOMarkedFor = $000001AF;
  fidPOEDIStatus = $000001B1;
  fidPOTotalQtyRcvd = $000001B2;
  fidPOTotalQtyDue = $000001B3;
  fidMarked = $00000250;
  fidVouPackageNumber = $000002CB;
  fidFullName = $000000EB;
  fidShipByWeight = $00001388;
  fidShipAmount = $00001389;
  fidShipWeight = $0000138A;
  fidHandAmount = $0000138B;
  fidOversize = $0000138C;
  fidProdAvail = $0000138D;
  fidQtySource = $0000138E;
  fidAvailDate = $0000138F;
  fidDisplay = $00001390;
  fidAvailThreshold = $00001391;
  fidInStockMsg = $00001392;
  fidOutStockMsg = $00001393;
  fidShipProvider = $00001394;
  fidShipType = $00001395;
  fidShipUnit = $00001396;
  fidAvailAtStore = $00001397;
  fidVouComm1 = $000002CC;
  fidVouComm10 = $000002D5;
  fidHistPurchAmt = $000000FC;
  fidHistDiscAmt = $000000FD;
  fidHistRetAmt = $000000FE;
  fidHistSalesCount = $000000FF;
  fidHistRetCount = $00000100;
  fidHistTotalCount = $00000101;
  fidHistPurchItemCount = $00000102;
  fidHistRetItemCount = $00000103;
  fidHistAvgAmt = $00000104;
  fidPOBillToHeading1 = $000001B4;
  fidPOBillToHeading2 = $000001B5;
  fidPOBillToHeading3 = $000001B6;
  fidPOShipToHeading1 = $000001B7;
  fidPOShipToHeading2 = $000001B8;
  fidPOShipToHeading3 = $000001B9;
  fidPOMarkedForHeading1 = $000001BA;
  fidPOMarkedForHeading2 = $000001BB;
  fidPOMarkedForHeading3 = $000001BC;
  fidStoreHeading1 = $00000249;
  fidStoreHeading2 = $0000024A;
  fidStoreHeading3 = $0000024B;
  fidArchived = $0000024C;
  fidSOTermsDetail = $00000251;
  fidPOFromSONum = $000001BD;
  fidVouPayeeAddr1 = $000002D6;
  fidVouPayeeAddr2 = $000002D7;
  fidVouPayeeAddr3 = $000002D8;
  fidVouPayeeZip = $000002D9;
  fidVouPayeeAcctNum = $000002DA;
  fidTONumber = $000003B6;
  fidSODepoBalance = $0000026F;
  fidSubtotalWTax = $00000236;
  fidSOTargetStoreHeading1 = $00000270;
  fidSOTargetStoreHeading2 = $00000271;
  fidSOTargetStoreHeading3 = $00000272;
  fidSOShipFromStoreHeading1 = $00000273;
  fidSOShipFromStoreHeading2 = $00000274;
  fidSOShipFromStoreHeading3 = $00000275;
  fidHistOrderAmt = $00000105;
  fidHistOrderItemCount = $00000106;
  fidHistItemSentCount = $00000107;
  fidHistDeposit = $00000108;
  fidHistDue = $00000109;
  fidDeptName10 = $0000001D;
  fidClassName10 = $0000001E;
  fidSubClassName10 = $0000001F;
  fidInvcIdx7 = $0000017F;
  fidSOStNum = $00000276;
  fidCustInactive = $0000010E;
  fidVouPayeeTitle = $000002DB;
  fidVouPayeeFName = $000002DC;
  fidVouPayeeLName = $000002DF;
  fidVouPayeePhone1 = $000002E0;
  fidVouPayeePhone2 = $000002E1;
  fidVouPayeeInfo1 = $000002E2;
  fidVouPayeeInfo2 = $000002E3;
  fidExtTax = $00000079;
  fidHistPurchCost = $0000010A;
  fidHistRetCost = $0000010B;
  fidHistVoucherCount = $0000010C;
  fidHistVoucherRetCount = $0000010D;
  fidHistAvgVoucherCost = $0000010F;
  fidHistAvgSOAmt = $00000110;
  fidHistAvgPOAmt = $00000111;
  fidHistItemRecvCount = $00000112;
  fidHistTotalVoucherCount = $00000113;
  fidMemoComm1 = $00000344;
  fidMemoComm10 = $0000034D;
  fidInvcIdx6 = $00000180;
  fidStation = $00000030;
  fidSlipComm1 = $0000039A;
  fidSlipComm10 = $000003A3;
  fidSlipToStoreHeading1 = $000003A4;
  fidSlipToStoreHeading2 = $000003A5;
  fidSlipToStoreHeading3 = $000003A6;
  fidSlipCopied = $000003A8;
  fidSlipODBCancelled = $000003AA;
  fidSlipPrice = $0000002D;
  fidSlipCost = $0000002E;
  fidSubLocID = $0000041A;
  fidSubLocName = $0000041B;
  fidSubLocSuspended = $0000041C;
  fidSubLocFrom = $0000041D;
  fidSubLocTo = $0000041E;
  fidSubLocFromName = $0000041F;
  fidSubLocToName = $00000420;
  fidMovNoteNumber = $00000421;
  fidMovDocItmRefNote = $00000422;
  fidMovNoteRefDoc = $00000423;
  fidMovNoteRefDocDate = $00000424;
  fidMovNoteRefDocType = $00000425;
  fidDocSID = $00000253;
  fidMovDocComment = $00000427;
  fidMovNoteReversed = $00000429;
  fidODSExported = $0000042A;
  fidBridgeExported = $0000042B;
  fidCMSExported = $0000042C;
  fidSecLvl = $00000252;
  fidSlipType = $000003AB;
  fidMovDocUDF1 = $0000042D;
  fidMovDocUDF4 = $00000430;
  fidMovDocUDFDate = $00000431;
  fidSubLocAssStore = $00000432;
  fidSubLocAssDCS = $00000433;
  fidSubLocSID = $00000434;
  fidMovNoteAcknowledged = $00000435;
  fidMovNoteType = $00000436;
  fidShipmentNum = $00000437;
  fidMovDocCartonNum = $00000438;
  fidMONumber = $00000439;
  fidMOPriority = $0000043A;
  fidMORemoteFlfl = $0000043B;
  fidMOMovementDate = $0000043C;
  fidSubLocQty = $0000043D;
  fidMovDocItmAckQty = $0000043E;
  fidMovNoteAckClerk = $0000043F;
  fidMovNoteAckDateTime = $00000440;
  fidSubLocDefault = $00000441;
  fidSubLocDefType = $00000442;
  fidSubLocSeg1 = $00000443;
  fidSubLocSeg2 = $00000444;
  fidSubLocSeg3 = $00000445;
  fidSubLocSingleItem = $00000446;
  fidMovNoteCrtSeqNum = $00000447;
  fidMovNoteCrtSeqCnt = $00000448;
  fidTotalQty = $00000255;
  fidHistoryRange = $00000114;
  fidMovNoteSource = $0000044A;
  fidTotalQtyMoved = $00000256;
  fidTotalQtyDue = $00000257;
  fidMkDnPrc = $0000044C;
  fidMkDnPWT = $0000044D;
  fidMkDn = $0000044E;
  fidMkDnPercent = $0000044F;
  fidMkDnMrgPercent = $00000450;
  fidMkDnMrg = $00000451;
  fidMkDnMupPercent = $00000452;
  fidMkDnMrgWTax = $00000453;
  fidMkDnCoef = $00000454;
  fidMkDnTax = $00000455;
  fidFrmrPrcPWT = $00000081;
  fidSOItmSentRemote = $0000027A;
  fidVendorFulfill = $00001398;
  fidCmpMin = $00000039;
  fidCmpMax = $0000003A;
  fidDesc3 = $000000C5;
  fidDesc4 = $000000C6;
  fidInvnUDFStr = $0000004B;
  fidInvnAux0 = $0000004E;
  fidInvnAux7 = $00000055;
  fidInvnFrstPrcPWT = $00000056;
  fidInvnUDFDate = $00000057;
  fidInvnSerialFlg = $00000058;
  fidFCC = $00000059;
  fidFCCType = $0000005A;
  fidKitItemType = $00000060;
  fidMaxDisc1 = $00000061;
  fidMaxDisc2 = $00000062;
  fidMinOrdQty = $00000063;
  fidVndrLeadTime = $000000C0;
  fidVndrListCst = $000000C1;
  fidTradeDiscPercent = $000000C2;
  fidInvnFrstPrc = $000000C3;
  fidInvnFrstPWT = $000000C4;
  fidCustAux0 = $00000118;
  fidCustAux11 = $00000123;
  fidCustDiscPercentAlwd = $00000124;
  fidCustSysDate = $00000125;
  fidScanUPC = $0000028A;
  fidSerialNum = $0000028B;
  fidTrackingNum = $0000028C;
  fidRefSONum = $00000277;
  fidSOHistDocType = $0000027B;
  fidSlipCompStore = $000003AC;
  fidSlipCompStoreDesc = $000003AD;
  fidInvnCostCode = $00000024;
  fidDocCostCode = $0000022F;
  fidLastRcvdCode = $00000025;
  fidRefDocNum = $0000012C;
  fidRefDocPostDt = $0000012D;
  fidReversed = $0000012E;
  fidReversal = $0000012F;
  fidSNQty = $000001BE;
  fidCommitted = $00000449;
  fidSODepoRvrsFlg = $00000342;
  fidKitItemQty = $00000130;
  fidKitComponent = $00000131;
  fidKitAllwSubst = $00000133;
  fidKitPrintItem = $00000134;
  fidKitPrintPrc = $00000135;
  fidDocItmKitFlg = $00000136;
  fidDocItmPkgItmNo = $00000137;
  fidVAT = $00000138;
  fidDocItmPkgOrgItmNo = $00000139;
  fidTOTransferFrom = $000003B7;
  fidTOFromHeading1 = $000003B8;
  fidTOFromHeading2 = $000003B9;
  fidTOFromHeading3 = $000003BA;
  fidTONotes1 = $000003BB;
  fidTONotes2 = $000003BC;
  fidTODate = $000003BD;
  fidTOActivateOn = $000003BE;
  fidTOLastActivity = $000003BF;
  fidTOIncomplete = $000003C0;
  fidTOAssigned = $000003C1;
  fidTODone = $000003C2;
  fidTORemaining = $000003C3;
  fidTOItmTotalQty = $000003CA;
  fidTOItmTotalQtySent = $000003CB;
  fidTOItmTotalQtyDue = $000003CC;
  fidNonInventory = $0000044B;
  fidFC1Total = $00000456;
  fidPhysicalQty = $00000457;
  fidDifferenceQty = $00000458;
  fidPOBillToHeading4 = $0000059C;
  fidPOBillToHeading5 = $0000059D;
  fidPOBillToHeading6 = $0000059E;
  fidPOShipToHeading4 = $0000059F;
  fidPOShipToHeading5 = $000005A0;
  fidPOShipToHeading6 = $000005A1;
  fidStoreHeading4 = $00000631;
  fidStoreHeading5 = $00000632;
  fidStoreHeading6 = $00000633;
  fidSOTargetStoreHeading4 = $00000658;
  fidSOTargetStoreHeading5 = $00000659;
  fidSOTargetStoreHeading6 = $0000065A;
  fidSOShipFromStoreHeading4 = $0000065B;
  fidSOShipFromStoreHeading5 = $0000065C;
  fidSOShipFromStoreHeading6 = $0000065D;
  fidSlipToStoreHeading4 = $0000078C;
  fidSlipToStoreHeading5 = $0000078D;
  fidSlipToStoreHeading6 = $0000078E;
  fidTOFromHeading4 = $000007A0;
  fidTOFromHeading5 = $000007A1;
  fidTOFromHeading6 = $000007A2;
  fidPOMarkedForHeading4 = $000005A2;
  fidPOMarkedForHeading5 = $000005A3;
  fidPOMarkedForHeading6 = $000005A4;
  fidVouAcctPCAmt = $000002E5;
  fidCustMarkedForDeletion = $00000126;
  fidRoundDiscPrc = $00000460;
  fidExtOrigPrice = $0000003D;
  fidEMail = $000000ED;
  fidOrigStoreStation = $00000461;
  fidExcludeFromWeb = $00001399;
  fidSlipDaysInTransit = $000003AE;
  fidSlipTargetUpdated = $000003AF;
  fidInvcUsr0 = $00000186;
  fidInvcUsr9 = $0000018F;
  fidAudited = $00000462;
  fidSlipTransferCompleted = $000003B0;
  fidSlipResolvedBy = $000003B1;
  fidSlipResolutionMethod = $000003B2;
  fidSlipResolutionTime = $000003B3;
  fidSaleDiscPercent = $00000463;
  fidSaleDisc = $00000464;
  fidTax2Prc = $00001B58;
  fidTax2Amt = $00001B59;
  fidAltTax1 = $00001B5A;
  fidTotalTaxAmt = $00001B5B;
  fidAltTax2 = $00001B5C;
  fidTaxArea2 = $00001B5D;
  fidDefSubLoc = $00000467;
  fidMovNoteShipNum = $00000468;
  fidBillToAux0 = $00001BBC;
  fidShipToAux0 = $00001C20;
  fidShipToAux11 = $00001C2B;
  fidBillToAux11 = $00001BC7;
  fidBillToUDF0 = $00001BC9;
  fidBillToUDF7 = $00001BD0;
  fidShipToUDF0 = $00001C2D;
  fidShipToUDF7 = $00001C34;
  fidWSSeqNo = $00000469;
  fidSeqNum = $0000046A;
  fidDataOrigin = $0000046B;
  fidChargeDueDate = $0000046C;
  fidQBListID = $0000046D;
  fidExtTax2 = $00001B5E;
  fidExtTotalTax = $00001B5F;
  fidVndrInvcTotal = $0000046F;
  fidVchrTotals = $00000470;
  fidReviewedBy = $00000471;
  fidReviewedDT = $00000472;
  fidApprovedBy = $00000473;
  fidApprovedDT = $00000474;
  fidUsrDscPrc = $00000466;
  fidVC2 = $00000475;
  fidVC7 = $0000047A;
  fidOrdCost2 = $0000047B;
  fidOrdCost7 = $00000480;
  fidUPC2 = $00000481;
  fidUPC7 = $00000486;
  fidALU2 = $00000487;
  fidALU7 = $0000048C;
  fidSubTotalWithoutTax = $00000232;
  fidSlipPackageNum = $00000FA0;
  fidObligated = $00001C35;
  fidPureDCS = $00001C36;
  fidBillToEMail = $00000216;
  fidShipToEMail = $0000022A;
  fidItemDetaxFlag = $00001C37;
  fidItemDetaxTaxP = $00001C38;
  fidItemDetaxTaxA = $00001C39;
  fidItemDetaxPWT = $00001C3A;
  fidDocVAT = $00001C3B;
  fidRefDocSID = $0000012B;
  fidPOFromSOFlag = $000001BF;
  fidPOTotalPrcTax = $000001C0;
  fidVouTotalPrice = $000001C1;
  fidVouTotalPrcTax = $000001C2;
  fidLotNum = $0000028D;
  fidInvnLotFlg = $0000028E;
  fidLotCrtDate = $0000028F;
  fidLotModDate = $00000290;
  fidLotExpDate = $00000291;
  fidCustCCNum = $00000127;
  fidCustCCExpYear = $00000128;
  fidCustCCExpMonth = $00000129;
  fidCustCCExpDate = $0000012A;
  fidCustCCNumUnmasked = $00001C3C;

// Constants for enum IndexIDs
type
  IndexIDs = TOleEnum;
const
  idxDeptsDC = $00000001;
  idxDeptsName = $00000001;
  idxCustLName = $00000001;
  idxCustSID = $00000002;
  idxCustPhone = $00000004;
  idxCustID = $00000006;
  idxCustCompany = $00000007;
  idxCustInfo = $00000008;
  idxCustUDF0 = $0000000A;
  idxCustUDF1 = $0000000B;
  idxCustUDF2 = $0000000C;
  idxCustUDF3 = $0000000D;
  idxCustUDF4 = $0000000E;
  idxCustUDF5 = $0000000F;
  idxCustUDF6 = $00000010;
  idxCustUDF7 = $00000011;
  idxVndrCode = $00000001;
  idxVndrCompany = $00000002;
  idxVndrLName = $00000003;
  idxVndrPhone = $00000004;
  idxVndrInfo = $00000005;
  idxVndrUDF0 = $00000006;
  idxVndrUDF1 = $00000007;
  idxVndrUDF2 = $00000008;
  idxVndrUDF3 = $00000009;
  idxVndrUDF4 = $0000000A;
  idxVndrUDF5 = $0000000B;
  idxVndrUDF6 = $0000000C;
  idxVndrUDF7 = $0000000D;
  idxItemsRecNo = $FFFFFFFF;
  idxItemsUPC = $00000001;
  idxItemsDC = $00000002;
  idxItemsALU = $00000003;
  idxItemsUDI0 = $00000004;
  idxItemsUDI1 = $00000005;
  idxSOrdStoreStaNumber = $00000001;
  idxPOrdNumber = $00000001;
  idxSOrdNumber = $00000007;
  idxTOrdNumber = $00000001;

// Constants for enum FieldTypes
type
  FieldTypes = TOleEnum;
const
  ftpstring = $00000001;
  ftpinteger = $00000002;
  ftpdouble = $00000003;
  ftpdate = $00000004;
  ftpboolean = $00000005;
  ftpenum = $00000006;

// Constants for enum VouPaidID
type
  VouPaidID = TOleEnum;
const
  vpDays = $00000000;
  vpCOD = $00000001;
  vpCredit = $00000002;
  vpReplace = $00000003;
  vpPrepaid = $00000004;
  vpDue = $00000005;
  vpPays = $00000006;
  vpEOM = $00000007;
  vpSplit = $00000008;

// Constants for enum TenderType
type
  TenderType = TOleEnum;
const
  ttCash = $00000001;
  ttCOD = $00000002;
  ttDeposit = $00000003;
  ttStoreCredit = $00000004;
  ttFC = $00000005;
  ttCheck = $00000006;
  ttCreditCard = $00000007;
  ttCharge = $00000008;
  ttPayments = $00000009;
  ttGift = $0000000A;
  ttDebitCard = $0000000C;
  ttGiftCard = $0000000B;

type

// *********************************************************************//
// Forward declaration of types defined in TypeLibrary                    
// *********************************************************************//
  IRdaField = interface;
  IRdaFieldDisp = dispinterface;
  IRdaDocument = interface;
  IRdaDocumentDisp = dispinterface;
  IRdaTable = interface;
  IRdaTableDisp = dispinterface;
  IRdaDirectAccess = interface;
  IRdaDirectAccessDisp = dispinterface;
  IRdaDB = interface;
  IRdaDBDisp = dispinterface;
  IRdaHistory = interface;
  IRdaHistoryDisp = dispinterface;
  IRdaInventory = interface;
  IRdaInventoryDisp = dispinterface;
  IRdaVouTerms = interface;
  IRdaVouTermsDisp = dispinterface;
  IRdaSO = interface;
  IRdaSODisp = dispinterface;
  IRdaCollection = interface;
  IRdaCollectionDisp = dispinterface;
  IRdaTender = interface;
  IRdaTenderDisp = dispinterface;
  IRdaTenderItem = interface;
  IRdaTenderItemDisp = dispinterface;
  IRdaStoreCredit = interface;
  IRdaStoreCreditDisp = dispinterface;
  IRdaFC = interface;
  IRdaFCDisp = dispinterface;
  IRdaCheck = interface;
  IRdaCheckDisp = dispinterface;
  IRdaCreditCard = interface;
  IRdaCreditCardDisp = dispinterface;
  IRdaCharge = interface;
  IRdaChargeDisp = dispinterface;
  IRdaPayments = interface;
  IRdaPaymentsDisp = dispinterface;
  IRdaGift = interface;
  IRdaGiftDisp = dispinterface;
  IRdaSubLocs = interface;
  IRdaSubLocsDisp = dispinterface;

// *********************************************************************//
// Declaration of CoClasses defined in Type Library                       
// (NOTE: Here we map each CoClass to its Default Interface)              
// *********************************************************************//
  Rda2Server = IRdaDB;


// *********************************************************************//
// Interface: IRdaField
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0F5-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaField = interface(IDispatch)
    ['{964CD0F5-F6BF-11D2-B5D1-00C04F689549}']
    function Get_FieldType: Integer; safecall;
    function Get_Size: Integer; safecall;
    function Get_ID: Integer; safecall;
    function Text: WideString; safecall;
    function Get_LookupList: IRdaCollection; safecall;
    function Get_Value: OleVariant; safecall;
    procedure Set_Value(Value: OleVariant); safecall;
    function Get_Name: WideString; safecall;
    function Get_Caption: WideString; safecall;
    function Get_Description: WideString; safecall;
    property FieldType: Integer read Get_FieldType;
    property Size: Integer read Get_Size;
    property ID: Integer read Get_ID;
    property LookupList: IRdaCollection read Get_LookupList;
    property Value: OleVariant read Get_Value write Set_Value;
    property Name: WideString read Get_Name;
    property Caption: WideString read Get_Caption;
    property Description: WideString read Get_Description;
  end;

// *********************************************************************//
// DispIntf:  IRdaFieldDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0F5-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaFieldDisp = dispinterface
    ['{964CD0F5-F6BF-11D2-B5D1-00C04F689549}']
    property FieldType: Integer readonly dispid 4;
    property Size: Integer readonly dispid 5;
    property ID: Integer readonly dispid 7;
    function Text: WideString; dispid 9;
    property LookupList: IRdaCollection readonly dispid 11;
    property Value: OleVariant dispid 12;
    property Name: WideString readonly dispid 13;
    property Caption: WideString readonly dispid 14;
    property Description: WideString readonly dispid 15;
  end;

// *********************************************************************//
// Interface: IRdaDocument
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0F9-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDocument = interface(IDispatch)
    ['{964CD0F9-F6BF-11D2-B5D1-00C04F689549}']
    function XMLSchema2Dir(const DirName: WideString; FullData: WordBool): WideString; safecall;
    function XMLDOMDocument(IncludeSchemaTag: WordBool): IXMLDOMDocument; safecall;
    function Get_CustomInterface: IDispatch; safecall;
    procedure Add2XMLNode(const XML: IXMLDOMNode; IncludeSchemaTag: WordBool); safecall;
    function Get_Name: WideString; safecall;
    procedure LoadFromStream(stream: OleVariant); safecall;
    function SaveToStream: OleVariant; safecall;
    function GetString(ID: Integer; out IsNull: WordBool): WideString; safecall;
    procedure SetString(const Value: WideString; ID: Integer); safecall;
    function GetInteger(ID: Integer; out IsNull: WordBool): Integer; safecall;
    procedure SetInteger(Value: Integer; ID: Integer); safecall;
    function GetDouble(ID: Integer; out IsNull: WordBool): Double; safecall;
    procedure SetDouble(Value: Double; ID: Integer); safecall;
    function GetDateTime(ID: Integer; out IsNull: WordBool): TDateTime; safecall;
    procedure SetDateTime(Value: TDateTime; ID: Integer); safecall;
    function GetBoolean(ID: Integer; out IsNull: WordBool): WordBool; safecall;
    procedure SetBoolean(Value: WordBool; ID: Integer); safecall;
    function GetSubDouble(ID: Integer; subid: Integer; out IsNull: WordBool): Double; safecall;
    procedure SetSubDouble(Value: Double; ID: Integer; subid: Integer); safecall;
    function Get_AllNestedDocNames: IRdaCollection; safecall;
    function Get_NestedDocByName(const Name: WideString): IRdaDocument; safecall;
    function Get_NestedDocByID(ID: Integer): IRdaDocument; safecall;
    function Get_AllFieldNames: IRdaCollection; safecall;
    function FieldByName(const Name: WideString): IRdaField; safecall;
    function FieldByID(ID: Integer): IRdaField; safecall;
    function Get_DescriptiveInfo: IXMLDOMDocument; safecall;
    function Get_Count: Integer; safecall;
    procedure Set_Count(Value: Integer); safecall;
    procedure SetPosition(Value: Integer); safecall;
    function GetInt64(ID: Integer; out IsNull: WordBool): Int64; safecall;
    procedure SetInt64(Value: Int64; ID: Integer); safecall;
    function Get_LastPosition: Integer; safecall;
    function Get_NoInventoryLookups: WordBool; safecall;
    procedure Set_NoInventoryLookups(Value: WordBool); safecall;
    function DesyncDetected: WordBool; safecall;
    procedure ResyncPosition; safecall;
    procedure ResyncToLastSetPosition; safecall;
    procedure RefreshProvider; safecall;
    procedure RefreshDocument; safecall;
    function Get_EditMode: WordBool; safecall;
    procedure Set_EditMode(Value: WordBool); safecall;
    property CustomInterface: IDispatch read Get_CustomInterface;
    property Name: WideString read Get_Name;
    property AllNestedDocNames: IRdaCollection read Get_AllNestedDocNames;
    property NestedDocByName[const Name: WideString]: IRdaDocument read Get_NestedDocByName;
    property NestedDocByID[ID: Integer]: IRdaDocument read Get_NestedDocByID;
    property AllFieldNames: IRdaCollection read Get_AllFieldNames;
    property DescriptiveInfo: IXMLDOMDocument read Get_DescriptiveInfo;
    property Count: Integer read Get_Count write Set_Count;
    property LastPosition: Integer read Get_LastPosition;
    property NoInventoryLookups: WordBool read Get_NoInventoryLookups write Set_NoInventoryLookups;
    property EditMode: WordBool read Get_EditMode write Set_EditMode;
  end;

// *********************************************************************//
// DispIntf:  IRdaDocumentDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0F9-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDocumentDisp = dispinterface
    ['{964CD0F9-F6BF-11D2-B5D1-00C04F689549}']
    function XMLSchema2Dir(const DirName: WideString; FullData: WordBool): WideString; dispid 4;
    function XMLDOMDocument(IncludeSchemaTag: WordBool): IXMLDOMDocument; dispid 6;
    property CustomInterface: IDispatch readonly dispid 7;
    procedure Add2XMLNode(const XML: IXMLDOMNode; IncludeSchemaTag: WordBool); dispid 8;
    property Name: WideString readonly dispid 1;
    procedure LoadFromStream(stream: OleVariant); dispid 2;
    function SaveToStream: OleVariant; dispid 3;
    function GetString(ID: Integer; out IsNull: WordBool): WideString; dispid 9;
    procedure SetString(const Value: WideString; ID: Integer); dispid 10;
    function GetInteger(ID: Integer; out IsNull: WordBool): Integer; dispid 13;
    procedure SetInteger(Value: Integer; ID: Integer); dispid 14;
    function GetDouble(ID: Integer; out IsNull: WordBool): Double; dispid 15;
    procedure SetDouble(Value: Double; ID: Integer); dispid 16;
    function GetDateTime(ID: Integer; out IsNull: WordBool): TDateTime; dispid 17;
    procedure SetDateTime(Value: TDateTime; ID: Integer); dispid 18;
    function GetBoolean(ID: Integer; out IsNull: WordBool): WordBool; dispid 19;
    procedure SetBoolean(Value: WordBool; ID: Integer); dispid 20;
    function GetSubDouble(ID: Integer; subid: Integer; out IsNull: WordBool): Double; dispid 21;
    procedure SetSubDouble(Value: Double; ID: Integer; subid: Integer); dispid 22;
    property AllNestedDocNames: IRdaCollection readonly dispid 23;
    property NestedDocByName[const Name: WideString]: IRdaDocument readonly dispid 24;
    property NestedDocByID[ID: Integer]: IRdaDocument readonly dispid 25;
    property AllFieldNames: IRdaCollection readonly dispid 5;
    function FieldByName(const Name: WideString): IRdaField; dispid 12;
    function FieldByID(ID: Integer): IRdaField; dispid 26;
    property DescriptiveInfo: IXMLDOMDocument readonly dispid 28;
    property Count: Integer dispid 11;
    procedure SetPosition(Value: Integer); dispid 27;
    function GetInt64(ID: Integer; out IsNull: WordBool): {??Int64}OleVariant; dispid 29;
    procedure SetInt64(Value: {??Int64}OleVariant; ID: Integer); dispid 30;
    property LastPosition: Integer readonly dispid 31;
    property NoInventoryLookups: WordBool dispid 32;
    function DesyncDetected: WordBool; dispid 33;
    procedure ResyncPosition; dispid 34;
    procedure ResyncToLastSetPosition; dispid 35;
    procedure RefreshProvider; dispid 36;
    procedure RefreshDocument; dispid 37;
    property EditMode: WordBool dispid 38;
  end;

// *********************************************************************//
// Interface: IRdaTable
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0FF-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaTable = interface(IDispatch)
    ['{964CD0FF-F6BF-11D2-B5D1-00C04F689549}']
    function Document: IRdaDocument; safecall;
    procedure Open; safecall;
    procedure Close; safecall;
    function Get_Active: WordBool; safecall;
    procedure Set_Active(Value: WordBool); safecall;
    function Get_Eof: WordBool; safecall;
    function Get_Bof: WordBool; safecall;
    function Get_Empty: WordBool; safecall;
    procedure First; safecall;
    procedure Last; safecall;
    procedure Next; safecall;
    procedure Prior; safecall;
    function Get_DirectAccess: IRdaDirectAccess; safecall;
    function Get_Bookmark: OleVariant; safecall;
    procedure Set_Bookmark(Value: OleVariant); safecall;
    procedure NewRecord; safecall;
    procedure PostRecord; safecall;
    function Find(const Value: WideString; ExactMatch: WordBool): WordBool; safecall;
    function Get_History: IRdaHistory; safecall;
    function Get_CustomInterface: IDispatch; safecall;
    function Get_UseBlockReadWrite: WordBool; safecall;
    procedure Set_UseBlockReadWrite(Value: WordBool); safecall;
    function Get_DataPath: WideString; safecall;
    procedure Set_DataPath(const Value: WideString); safecall;
    procedure EraseRecord; safecall;
    function Get_NoSequences: WordBool; safecall;
    procedure Set_NoSequences(Value: WordBool); safecall;
    function Get_IsRecordDeleted: WordBool; safecall;
    function Get_Name: WideString; safecall;
    function Get_ActiveIndexName: WideString; safecall;
    procedure Set_ActiveIndexName(const Value: WideString); safecall;
    function Get_ActiveIndexID: Integer; safecall;
    procedure Set_ActiveIndexID(Value: Integer); safecall;
    function Get_IndexCount: Integer; safecall;
    function Get_AllIndexNames: IRdaCollection; safecall;
    function Get_FileName: WideString; safecall;
    procedure Set_FileName(const Value: WideString); safecall;
    procedure SetDocumentFlag(Bookmark: OleVariant; ID: Integer; FlagValue: WordBool); safecall;
    function Get_AutoCreate: WordBool; safecall;
    procedure Set_AutoCreate(Value: WordBool); safecall;
    function Get_AutoUpdateCreationTime: WordBool; safecall;
    procedure Set_AutoUpdateCreationTime(Value: WordBool); safecall;
    property Active: WordBool read Get_Active write Set_Active;
    property Eof: WordBool read Get_Eof;
    property Bof: WordBool read Get_Bof;
    property Empty: WordBool read Get_Empty;
    property DirectAccess: IRdaDirectAccess read Get_DirectAccess;
    property Bookmark: OleVariant read Get_Bookmark write Set_Bookmark;
    property History: IRdaHistory read Get_History;
    property CustomInterface: IDispatch read Get_CustomInterface;
    property UseBlockReadWrite: WordBool read Get_UseBlockReadWrite write Set_UseBlockReadWrite;
    property DataPath: WideString read Get_DataPath write Set_DataPath;
    property NoSequences: WordBool read Get_NoSequences write Set_NoSequences;
    property IsRecordDeleted: WordBool read Get_IsRecordDeleted;
    property Name: WideString read Get_Name;
    property ActiveIndexName: WideString read Get_ActiveIndexName write Set_ActiveIndexName;
    property ActiveIndexID: Integer read Get_ActiveIndexID write Set_ActiveIndexID;
    property IndexCount: Integer read Get_IndexCount;
    property AllIndexNames: IRdaCollection read Get_AllIndexNames;
    property FileName: WideString read Get_FileName write Set_FileName;
    property AutoCreate: WordBool read Get_AutoCreate write Set_AutoCreate;
    property AutoUpdateCreationTime: WordBool read Get_AutoUpdateCreationTime write Set_AutoUpdateCreationTime;
  end;

// *********************************************************************//
// DispIntf:  IRdaTableDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD0FF-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaTableDisp = dispinterface
    ['{964CD0FF-F6BF-11D2-B5D1-00C04F689549}']
    function Document: IRdaDocument; dispid 4;
    procedure Open; dispid 6;
    procedure Close; dispid 7;
    property Active: WordBool dispid 8;
    property Eof: WordBool readonly dispid 11;
    property Bof: WordBool readonly dispid 12;
    property Empty: WordBool readonly dispid 13;
    procedure First; dispid 14;
    procedure Last; dispid 15;
    procedure Next; dispid 16;
    procedure Prior; dispid 17;
    property DirectAccess: IRdaDirectAccess readonly dispid 19;
    property Bookmark: OleVariant dispid 18;
    procedure NewRecord; dispid 22;
    procedure PostRecord; dispid 23;
    function Find(const Value: WideString; ExactMatch: WordBool): WordBool; dispid 9;
    property History: IRdaHistory readonly dispid 10;
    property CustomInterface: IDispatch readonly dispid 21;
    property UseBlockReadWrite: WordBool dispid 24;
    property DataPath: WideString dispid 25;
    procedure EraseRecord; dispid 26;
    property NoSequences: WordBool dispid 27;
    property IsRecordDeleted: WordBool readonly dispid 28;
    property Name: WideString readonly dispid 1;
    property ActiveIndexName: WideString dispid 2;
    property ActiveIndexID: Integer dispid 3;
    property IndexCount: Integer readonly dispid 5;
    property AllIndexNames: IRdaCollection readonly dispid 20;
    property FileName: WideString dispid 29;
    procedure SetDocumentFlag(Bookmark: OleVariant; ID: Integer; FlagValue: WordBool); dispid 30;
    property AutoCreate: WordBool dispid 31;
    property AutoUpdateCreationTime: WordBool dispid 32;
  end;

// *********************************************************************//
// Interface: IRdaDirectAccess
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD106-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDirectAccess = interface(IDispatch)
    ['{964CD106-F6BF-11D2-B5D1-00C04F689549}']
    function Get_RecordCount: Integer; safecall;
    function Get_RecordNumber: Integer; safecall;
    function GotoRecord(RecNo: Integer): WordBool; safecall;
    property RecordCount: Integer read Get_RecordCount;
    property RecordNumber: Integer read Get_RecordNumber;
  end;

// *********************************************************************//
// DispIntf:  IRdaDirectAccessDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD106-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDirectAccessDisp = dispinterface
    ['{964CD106-F6BF-11D2-B5D1-00C04F689549}']
    property RecordCount: Integer readonly dispid 1;
    property RecordNumber: Integer readonly dispid 2;
    function GotoRecord(RecNo: Integer): WordBool; dispid 3;
  end;

// *********************************************************************//
// Interface: IRdaDB
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD10E-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDB = interface(IDispatch)
    ['{964CD10E-F6BF-11D2-B5D1-00C04F689549}']
    function Get_Preferences: IXMLDOMDocument; safecall;
    procedure UpdatePreferences(const Preference: IXMLDOMElement); safecall;
    procedure Connect(const DataPath: WideString; Workstation: Integer; const UserName: WideString; 
                      const Password: WideString); safecall;
    procedure Disconnect; safecall;
    function Get_Connected: WordBool; safecall;
    function CreateTableByName(const Name: WideString): IRdaTable; safecall;
    function CreateTableByID(TableID: Integer): IRdaTable; safecall;
    function Get_AllTableNames: IRdaCollection; safecall;
    property Preferences: IXMLDOMDocument read Get_Preferences;
    property Connected: WordBool read Get_Connected;
    property AllTableNames: IRdaCollection read Get_AllTableNames;
  end;

// *********************************************************************//
// DispIntf:  IRdaDBDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {964CD10E-F6BF-11D2-B5D1-00C04F689549}
// *********************************************************************//
  IRdaDBDisp = dispinterface
    ['{964CD10E-F6BF-11D2-B5D1-00C04F689549}']
    property Preferences: IXMLDOMDocument readonly dispid 4;
    procedure UpdatePreferences(const Preference: IXMLDOMElement); dispid 5;
    procedure Connect(const DataPath: WideString; Workstation: Integer; const UserName: WideString; 
                      const Password: WideString); dispid 1;
    procedure Disconnect; dispid 2;
    property Connected: WordBool readonly dispid 3;
    function CreateTableByName(const Name: WideString): IRdaTable; dispid 6;
    function CreateTableByID(TableID: Integer): IRdaTable; dispid 7;
    property AllTableNames: IRdaCollection readonly dispid 9;
  end;

// *********************************************************************//
// Interface: IRdaHistory
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {8922D311-4C22-11D3-BE06-00A0C9A79FF0}
// *********************************************************************//
  IRdaHistory = interface(IDispatch)
    ['{8922D311-4C22-11D3-BE06-00A0C9A79FF0}']
    function Get_Year: Integer; safecall;
    function Get_Month: Integer; safecall;
    procedure SetMonthYear(Month: Integer; Year: Integer); safecall;
    property Year: Integer read Get_Year;
    property Month: Integer read Get_Month;
  end;

// *********************************************************************//
// DispIntf:  IRdaHistoryDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {8922D311-4C22-11D3-BE06-00A0C9A79FF0}
// *********************************************************************//
  IRdaHistoryDisp = dispinterface
    ['{8922D311-4C22-11D3-BE06-00A0C9A79FF0}']
    property Year: Integer readonly dispid 1;
    property Month: Integer readonly dispid 2;
    procedure SetMonthYear(Month: Integer; Year: Integer); dispid 3;
  end;

// *********************************************************************//
// Interface: IRdaInventory
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {14930A21-51B7-11D3-BE10-00A0C9A79FF0}
// *********************************************************************//
  IRdaInventory = interface(IDispatch)
    ['{14930A21-51B7-11D3-BE10-00A0C9A79FF0}']
    function Get_UseMulti: WordBool; safecall;
    procedure Set_UseMulti(Value: WordBool); safecall;
    function Get_UsePrice: WordBool; safecall;
    procedure Set_UsePrice(Value: WordBool); safecall;
    function Get_UseMinMax: WordBool; safecall;
    procedure Set_UseMinMax(Value: WordBool); safecall;
    function Get_UseIntransit: WordBool; safecall;
    procedure Set_UseIntransit(Value: WordBool); safecall;
    function Get_UseSroQ: WordBool; safecall;
    procedure Set_UseSroQ(Value: WordBool); safecall;
    function Get_UseProm: WordBool; safecall;
    procedure Set_UseProm(Value: WordBool); safecall;
    procedure ConnectItemToStyle(ItemID: Integer; StyleItemID: Integer); safecall;
    procedure DisconnectItemFromStyle(ItemID: Integer); safecall;
    function StyleItems(ItemNo: Integer): OleVariant; safecall;
    property UseMulti: WordBool read Get_UseMulti write Set_UseMulti;
    property UsePrice: WordBool read Get_UsePrice write Set_UsePrice;
    property UseMinMax: WordBool read Get_UseMinMax write Set_UseMinMax;
    property UseIntransit: WordBool read Get_UseIntransit write Set_UseIntransit;
    property UseSroQ: WordBool read Get_UseSroQ write Set_UseSroQ;
    property UseProm: WordBool read Get_UseProm write Set_UseProm;
  end;

// *********************************************************************//
// DispIntf:  IRdaInventoryDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {14930A21-51B7-11D3-BE10-00A0C9A79FF0}
// *********************************************************************//
  IRdaInventoryDisp = dispinterface
    ['{14930A21-51B7-11D3-BE10-00A0C9A79FF0}']
    property UseMulti: WordBool dispid 1;
    property UsePrice: WordBool dispid 2;
    property UseMinMax: WordBool dispid 3;
    property UseIntransit: WordBool dispid 4;
    property UseSroQ: WordBool dispid 5;
    property UseProm: WordBool dispid 6;
    procedure ConnectItemToStyle(ItemID: Integer; StyleItemID: Integer); dispid 7;
    procedure DisconnectItemFromStyle(ItemID: Integer); dispid 8;
    function StyleItems(ItemNo: Integer): OleVariant; dispid 10;
  end;

// *********************************************************************//
// Interface: IRdaVouTerms
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {E3282BB4-B4A6-11D3-BE9A-00A0C9A79FF0}
// *********************************************************************//
  IRdaVouTerms = interface(IDispatch)
    ['{E3282BB4-B4A6-11D3-BE9A-00A0C9A79FF0}']
    function Get_Kind: VouPaidID; safecall;
    procedure Set_Kind(Value: VouPaidID); safecall;
    procedure Get_PercentDays(Index: Integer; out Percent: Double; out Days: Integer); safecall;
    procedure Set_PercentDays(Index: Integer; Percent: Double; Days: Integer); safecall;
    function Get_Date: TDateTime; safecall;
    procedure Set_Date(Value: TDateTime); safecall;
    function Get_Split(Kind: VouPaidID): Double; safecall;
    procedure Set_Split(Kind: VouPaidID; Value: Double); safecall;
    function Get_SplitTotal: Double; safecall;
    property Kind: VouPaidID read Get_Kind write Set_Kind;
    property Date: TDateTime read Get_Date write Set_Date;
    property Split[Kind: VouPaidID]: Double read Get_Split write Set_Split;
    property SplitTotal: Double read Get_SplitTotal;
  end;

// *********************************************************************//
// DispIntf:  IRdaVouTermsDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {E3282BB4-B4A6-11D3-BE9A-00A0C9A79FF0}
// *********************************************************************//
  IRdaVouTermsDisp = dispinterface
    ['{E3282BB4-B4A6-11D3-BE9A-00A0C9A79FF0}']
    property Kind: VouPaidID dispid 1;
    procedure Get_PercentDays(Index: Integer; out Percent: Double; out Days: Integer); dispid 2;
    procedure Set_PercentDays(Index: Integer; Percent: Double; Days: Integer); dispid 4;
    property Date: TDateTime dispid 5;
    property Split[Kind: VouPaidID]: Double dispid 6;
    property SplitTotal: Double readonly dispid 3;
  end;

// *********************************************************************//
// Interface: IRdaSO
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {72EE69B6-3B71-412D-B70B-A764F5364D73}
// *********************************************************************//
  IRdaSO = interface(IDispatch)
    ['{72EE69B6-3B71-412D-B70B-A764F5364D73}']
    procedure AddDeposit; safecall;
  end;

// *********************************************************************//
// DispIntf:  IRdaSODisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {72EE69B6-3B71-412D-B70B-A764F5364D73}
// *********************************************************************//
  IRdaSODisp = dispinterface
    ['{72EE69B6-3B71-412D-B70B-A764F5364D73}']
    procedure AddDeposit; dispid 1;
  end;

// *********************************************************************//
// Interface: IRdaCollection
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {E3206693-419E-464B-AEA6-2FB78E080C27}
// *********************************************************************//
  IRdaCollection = interface(IDispatch)
    ['{E3206693-419E-464B-AEA6-2FB78E080C27}']
    function Get_length: Integer; safecall;
    function Get__newEnum: IUnknown; safecall;
    function item(Index: Integer): OleVariant; safecall;
    property length: Integer read Get_length;
    property _newEnum: IUnknown read Get__newEnum;
  end;

// *********************************************************************//
// DispIntf:  IRdaCollectionDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {E3206693-419E-464B-AEA6-2FB78E080C27}
// *********************************************************************//
  IRdaCollectionDisp = dispinterface
    ['{E3206693-419E-464B-AEA6-2FB78E080C27}']
    property length: Integer readonly dispid 1500;
    property _newEnum: IUnknown readonly dispid -4;
    function item(Index: Integer): OleVariant; dispid 0;
  end;

// *********************************************************************//
// Interface: IRdaTender
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {1C30A1A6-5BD3-4888-B067-0FF543DD6ACF}
// *********************************************************************//
  IRdaTender = interface(IDispatch)
    ['{1C30A1A6-5BD3-4888-B067-0FF543DD6ACF}']
    function Get_TenderItems: IRdaCollection; safecall;
    function Get_XML: IXMLDOMDocument; safecall;
    procedure Set_XML(const Value: IXMLDOMDocument); safecall;
    function AddItem(AType: TenderType): OleVariant; safecall;
    procedure DeleteItem(Index: Integer); safecall;
    function Get_Sum: Double; safecall;
    function Get_Undefined: Double; safecall;
    function Get_RoundedUndefined: Double; safecall;
    function Get_CreditCardIsRounded: WordBool; safecall;
    property TenderItems: IRdaCollection read Get_TenderItems;
    property XML: IXMLDOMDocument read Get_XML write Set_XML;
    property Sum: Double read Get_Sum;
    property Undefined: Double read Get_Undefined;
    property RoundedUndefined: Double read Get_RoundedUndefined;
    property CreditCardIsRounded: WordBool read Get_CreditCardIsRounded;
  end;

// *********************************************************************//
// DispIntf:  IRdaTenderDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {1C30A1A6-5BD3-4888-B067-0FF543DD6ACF}
// *********************************************************************//
  IRdaTenderDisp = dispinterface
    ['{1C30A1A6-5BD3-4888-B067-0FF543DD6ACF}']
    property TenderItems: IRdaCollection readonly dispid 2;
    property XML: IXMLDOMDocument dispid 3;
    function AddItem(AType: TenderType): OleVariant; dispid 1;
    procedure DeleteItem(Index: Integer); dispid 4;
    property Sum: Double readonly dispid 5;
    property Undefined: Double readonly dispid 6;
    property RoundedUndefined: Double readonly dispid 7;
    property CreditCardIsRounded: WordBool readonly dispid 8;
  end;

// *********************************************************************//
// Interface: IRdaTenderItem
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {577CC94E-ADB9-4BCC-ACFA-FEBA5513A911}
// *********************************************************************//
  IRdaTenderItem = interface(IDispatch)
    ['{577CC94E-ADB9-4BCC-ACFA-FEBA5513A911}']
    function Get_Amount: Double; safecall;
    procedure Set_Amount(Value: Double); safecall;
    function Get_Desc: WideString; safecall;
    procedure Set_Desc(const Value: WideString); safecall;
    function Get_Info: WideString; safecall;
    procedure Set_Info(const Value: WideString); safecall;
    function Get_TenderType: TenderType; safecall;
    property Amount: Double read Get_Amount write Set_Amount;
    property Desc: WideString read Get_Desc write Set_Desc;
    property Info: WideString read Get_Info write Set_Info;
    property TenderType: TenderType read Get_TenderType;
  end;

// *********************************************************************//
// DispIntf:  IRdaTenderItemDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {577CC94E-ADB9-4BCC-ACFA-FEBA5513A911}
// *********************************************************************//
  IRdaTenderItemDisp = dispinterface
    ['{577CC94E-ADB9-4BCC-ACFA-FEBA5513A911}']
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaStoreCredit
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {EEC3D839-D41C-4F80-A8AA-0FA61C34AAD1}
// *********************************************************************//
  IRdaStoreCredit = interface(IRdaTenderItem)
    ['{EEC3D839-D41C-4F80-A8AA-0FA61C34AAD1}']
    function Get_StoreCreditID: WideString; safecall;
    procedure Set_StoreCreditID(const Value: WideString); safecall;
    procedure InitStoreCreditID(Increment: WordBool); safecall;
    property StoreCreditID: WideString read Get_StoreCreditID write Set_StoreCreditID;
  end;

// *********************************************************************//
// DispIntf:  IRdaStoreCreditDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {EEC3D839-D41C-4F80-A8AA-0FA61C34AAD1}
// *********************************************************************//
  IRdaStoreCreditDisp = dispinterface
    ['{EEC3D839-D41C-4F80-A8AA-0FA61C34AAD1}']
    property StoreCreditID: WideString dispid 5;
    procedure InitStoreCreditID(Increment: WordBool); dispid 7;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaFC
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {C0C6922C-27A6-4D68-8599-F9094079B982}
// *********************************************************************//
  IRdaFC = interface(IRdaTenderItem)
    ['{C0C6922C-27A6-4D68-8599-F9094079B982}']
    function Get_FCName: WideString; safecall;
    procedure Set_FCName(const Value: WideString); safecall;
    function Get_FCAmount: Double; safecall;
    procedure Set_FCAmount(Value: Double); safecall;
    property FCName: WideString read Get_FCName write Set_FCName;
    property FCAmount: Double read Get_FCAmount write Set_FCAmount;
  end;

// *********************************************************************//
// DispIntf:  IRdaFCDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {C0C6922C-27A6-4D68-8599-F9094079B982}
// *********************************************************************//
  IRdaFCDisp = dispinterface
    ['{C0C6922C-27A6-4D68-8599-F9094079B982}']
    property FCName: WideString dispid 5;
    property FCAmount: Double dispid 6;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaCheck
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {70D47F88-F986-4F8C-8437-342AE60CBDAD}
// *********************************************************************//
  IRdaCheck = interface(IRdaTenderItem)
    ['{70D47F88-F986-4F8C-8437-342AE60CBDAD}']
    function Get_CheckNumber: WideString; safecall;
    procedure Set_CheckNumber(const Value: WideString); safecall;
    function Get_CustomerName: WideString; safecall;
    procedure Set_CustomerName(const Value: WideString); safecall;
    function Get_BankNumber: WideString; safecall;
    procedure Set_BankNumber(const Value: WideString); safecall;
    function Get_StateCode: WideString; safecall;
    procedure Set_StateCode(const Value: WideString); safecall;
    function Get_DriverLicenseNumber: WideString; safecall;
    procedure Set_DriverLicenseNumber(const Value: WideString); safecall;
    function Get_DateOfBirth: TDateTime; safecall;
    procedure Set_DateOfBirth(Value: TDateTime); safecall;
    property CheckNumber: WideString read Get_CheckNumber write Set_CheckNumber;
    property CustomerName: WideString read Get_CustomerName write Set_CustomerName;
    property BankNumber: WideString read Get_BankNumber write Set_BankNumber;
    property StateCode: WideString read Get_StateCode write Set_StateCode;
    property DriverLicenseNumber: WideString read Get_DriverLicenseNumber write Set_DriverLicenseNumber;
    property DateOfBirth: TDateTime read Get_DateOfBirth write Set_DateOfBirth;
  end;

// *********************************************************************//
// DispIntf:  IRdaCheckDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {70D47F88-F986-4F8C-8437-342AE60CBDAD}
// *********************************************************************//
  IRdaCheckDisp = dispinterface
    ['{70D47F88-F986-4F8C-8437-342AE60CBDAD}']
    property CheckNumber: WideString dispid 5;
    property CustomerName: WideString dispid 6;
    property BankNumber: WideString dispid 7;
    property StateCode: WideString dispid 8;
    property DriverLicenseNumber: WideString dispid 9;
    property DateOfBirth: TDateTime dispid 10;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaCreditCard
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {08015E16-453E-459E-832D-3DF4C1855EE7}
// *********************************************************************//
  IRdaCreditCard = interface(IRdaTenderItem)
    ['{08015E16-453E-459E-832D-3DF4C1855EE7}']
    function Get_CardType: WideString; safecall;
    procedure Set_CardType(const Value: WideString); safecall;
    function Get_CardNumber: WideString; safecall;
    procedure Set_CardNumber(const Value: WideString); safecall;
    function Get_ExpMonth: Integer; safecall;
    procedure Set_ExpMonth(Value: Integer); safecall;
    function Get_ExpYear: Integer; safecall;
    procedure Set_ExpYear(Value: Integer); safecall;
    function Get_AuthorizationNum: WideString; safecall;
    procedure Set_AuthorizationNum(const Value: WideString); safecall;
    function Get_ReferenceNum: WideString; safecall;
    procedure Set_ReferenceNum(const Value: WideString); safecall;
    function Get_ControlNum: WideString; safecall;
    procedure Set_ControlNum(const Value: WideString); safecall;
    property CardType: WideString read Get_CardType write Set_CardType;
    property CardNumber: WideString read Get_CardNumber write Set_CardNumber;
    property ExpMonth: Integer read Get_ExpMonth write Set_ExpMonth;
    property ExpYear: Integer read Get_ExpYear write Set_ExpYear;
    property AuthorizationNum: WideString read Get_AuthorizationNum write Set_AuthorizationNum;
    property ReferenceNum: WideString read Get_ReferenceNum write Set_ReferenceNum;
    property ControlNum: WideString read Get_ControlNum write Set_ControlNum;
  end;

// *********************************************************************//
// DispIntf:  IRdaCreditCardDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {08015E16-453E-459E-832D-3DF4C1855EE7}
// *********************************************************************//
  IRdaCreditCardDisp = dispinterface
    ['{08015E16-453E-459E-832D-3DF4C1855EE7}']
    property CardType: WideString dispid 5;
    property CardNumber: WideString dispid 6;
    property ExpMonth: Integer dispid 7;
    property ExpYear: Integer dispid 8;
    property AuthorizationNum: WideString dispid 9;
    property ReferenceNum: WideString dispid 10;
    property ControlNum: WideString dispid 11;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaCharge
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {BC2DA74F-4D0F-47E7-8872-FCFF3B8EA50C}
// *********************************************************************//
  IRdaCharge = interface(IRdaTenderItem)
    ['{BC2DA74F-4D0F-47E7-8872-FCFF3B8EA50C}']
    function Get_NetDays: Shortint; safecall;
    procedure Set_NetDays(Value: Shortint); safecall;
    function Get_DiscountDays: Shortint; safecall;
    procedure Set_DiscountDays(Value: Shortint); safecall;
    function Get_DiscountPercent: Double; safecall;
    procedure Set_DiscountPercent(Value: Double); safecall;
    property NetDays: Shortint read Get_NetDays write Set_NetDays;
    property DiscountDays: Shortint read Get_DiscountDays write Set_DiscountDays;
    property DiscountPercent: Double read Get_DiscountPercent write Set_DiscountPercent;
  end;

// *********************************************************************//
// DispIntf:  IRdaChargeDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {BC2DA74F-4D0F-47E7-8872-FCFF3B8EA50C}
// *********************************************************************//
  IRdaChargeDisp = dispinterface
    ['{BC2DA74F-4D0F-47E7-8872-FCFF3B8EA50C}']
    property NetDays: {??Shortint}OleVariant dispid 5;
    property DiscountDays: {??Shortint}OleVariant dispid 6;
    property DiscountPercent: Double dispid 7;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaPayments
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {2D6C1E54-2CDD-438D-B754-FEB805A65B77}
// *********************************************************************//
  IRdaPayments = interface(IRdaTenderItem)
    ['{2D6C1E54-2CDD-438D-B754-FEB805A65B77}']
    function Get_NumOfPayments: Integer; safecall;
    procedure Set_NumOfPayments(Value: Integer); safecall;
    function Get_PaymentAmount: Double; safecall;
    procedure Set_PaymentAmount(Value: Double); safecall;
    function Get_StartingDate: TDateTime; safecall;
    procedure Set_StartingDate(Value: TDateTime); safecall;
    property NumOfPayments: Integer read Get_NumOfPayments write Set_NumOfPayments;
    property PaymentAmount: Double read Get_PaymentAmount write Set_PaymentAmount;
    property StartingDate: TDateTime read Get_StartingDate write Set_StartingDate;
  end;

// *********************************************************************//
// DispIntf:  IRdaPaymentsDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {2D6C1E54-2CDD-438D-B754-FEB805A65B77}
// *********************************************************************//
  IRdaPaymentsDisp = dispinterface
    ['{2D6C1E54-2CDD-438D-B754-FEB805A65B77}']
    property NumOfPayments: Integer dispid 5;
    property PaymentAmount: Double dispid 6;
    property StartingDate: TDateTime dispid 7;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaGift
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {058DB337-D8A0-4308-B720-973F113D089B}
// *********************************************************************//
  IRdaGift = interface(IRdaTenderItem)
    ['{058DB337-D8A0-4308-B720-973F113D089B}']
    function Get_GiftNumber: WideString; safecall;
    procedure Set_GiftNumber(const Value: WideString); safecall;
    procedure InitGiftNumber(Increment: WordBool); safecall;
    property GiftNumber: WideString read Get_GiftNumber write Set_GiftNumber;
  end;

// *********************************************************************//
// DispIntf:  IRdaGiftDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {058DB337-D8A0-4308-B720-973F113D089B}
// *********************************************************************//
  IRdaGiftDisp = dispinterface
    ['{058DB337-D8A0-4308-B720-973F113D089B}']
    property GiftNumber: WideString dispid 5;
    procedure InitGiftNumber(Increment: WordBool); dispid 6;
    property Amount: Double dispid 1;
    property Desc: WideString dispid 2;
    property Info: WideString dispid 3;
    property TenderType: TenderType readonly dispid 4;
  end;

// *********************************************************************//
// Interface: IRdaSubLocs
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {0A959019-0EB6-47CE-88AA-436C84191FB2}
// *********************************************************************//
  IRdaSubLocs = interface(IDispatch)
    ['{0A959019-0EB6-47CE-88AA-436C84191FB2}']
    function Get_ItemNo: Integer; safecall;
    procedure Set_ItemNo(Value: Integer); safecall;
    function Get_ItemSID: Int64; safecall;
    procedure Set_ItemSID(Value: Int64); safecall;
    function Get_LocZeroQty: Double; safecall;
    procedure Set_LocZeroQty(Value: Double); safecall;
    function Get_Store: Integer; safecall;
    procedure Set_Store(Value: Integer); safecall;
    property ItemNo: Integer read Get_ItemNo write Set_ItemNo;
    property ItemSID: Int64 read Get_ItemSID write Set_ItemSID;
    property LocZeroQty: Double read Get_LocZeroQty write Set_LocZeroQty;
    property Store: Integer read Get_Store write Set_Store;
  end;

// *********************************************************************//
// DispIntf:  IRdaSubLocsDisp
// Flags:     (4416) Dual OleAutomation Dispatchable
// GUID:      {0A959019-0EB6-47CE-88AA-436C84191FB2}
// *********************************************************************//
  IRdaSubLocsDisp = dispinterface
    ['{0A959019-0EB6-47CE-88AA-436C84191FB2}']
    property ItemNo: Integer dispid 1;
    property ItemSID: {??Int64}OleVariant dispid 2;
    property LocZeroQty: Double dispid 3;
    property Store: Integer dispid 4;
  end;

// *********************************************************************//
// The Class CoRda2Server provides a Create and CreateRemote method to          
// create instances of the default interface IRdaDB exposed by              
// the CoClass Rda2Server. The functions are intended to be used by             
// clients wishing to automate the CoClass objects exposed by the         
// server of this typelibrary.                                            
// *********************************************************************//
  CoRda2Server = class
    class function Create: IRdaDB;
    class function CreateRemote(const MachineName: string): IRdaDB;
  end;

implementation

uses ComObj;

class function CoRda2Server.Create: IRdaDB;
begin
  Result := CreateComObject(CLASS_Rda2Server) as IRdaDB;
end;

class function CoRda2Server.CreateRemote(const MachineName: string): IRdaDB;
begin
  Result := CreateRemoteComObject(MachineName, CLASS_Rda2Server) as IRdaDB;
end;

end.
