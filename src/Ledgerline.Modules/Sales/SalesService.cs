using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Tax;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Sales;

public sealed record UpsertCustomerPostingGroupRequest(
    string Code,
    string Description,
    int ReceivablesAccountId,
    int? SalesRevenueAccountId = null,
    int? PaymentDiscDebitAccountId = null,
    int? PaymentDiscCreditAccountId = null,
    int? PaymentDiscToleranceDebitAccountId = null,
    int? PaymentDiscToleranceCreditAccountId = null,
    int? PaymentToleranceDebitAccountId = null,
    int? PaymentToleranceCreditAccountId = null,
    int? RoundingAccountId = null,
    int? ServiceChargeAccountId = null,
    int? InterestAccountId = null,
    int? AdditionalFeeAccountId = null,
    int? CurrApplnRoundingDebitAccountId = null,
    int? CurrApplnRoundingCreditAccountId = null);

public sealed record UpsertCustomerRequest(
    string Name,
    string PostingGroupCode,
    string? CustomerNo = null,
    string VatBusGroupCode = "DOMESTIC",
    string CurrencyCode = "",
    string TaxId = "",
    string Email = "",
    string Phone = "",
    string Address = "",
    int PaymentTermsDays = 30,
    decimal CreditLimit = 0m,
    bool Blocked = false,
    string? Name2 = null,
    string? LocalName = null,
    string? LocalAddress = null,
    string? Kind = null,
    string? Contact = null,
    string? MobilePhoneNo = null,
    string? HomePage = null,
    string? TaxBranchCode = null,
    string? AddressLine2 = null,
    string? City = null,
    string? CountryCode = null,
    string? PostalCode = null,
    string? DefaultPaymentMethodCode = null,
    string? SalespersonCode = null,
    string? LanguageCode = null,
    bool? PricesIncludingVat = null,
    string? ApplicationMethod = null,
    string? ReminderTermsCode = null,
    string? FinanceChargeTermsCode = null,
    string? CustomerPriceGroupCode = null,
    string? CustomerDiscountGroupCode = null);

public sealed record SalesLineInput(
    SalesLineType LineType,
    decimal Quantity,
    decimal UnitPrice,
    int? GlAccountId = null,
    int? ItemId = null,
    string LocationCode = "",
    string Description = "",
    string VatProdGroupCode = "",
    string LotNo = "",
    string SerialNo = "");

public sealed record CreateSalesDocumentRequest(
    SalesDocType DocumentType,
    int CustomerId,
    DateOnly PostingDate,
    IReadOnlyList<SalesLineInput> Lines,
    bool PricesIncludeTax = false,
    string Description = "",
    string ExternalDocumentNo = "",
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    string? DocumentNo = null);

public sealed record OrderLineQuantityInput(int OrderLineId, decimal Quantity);

public sealed record ShipSalesOrderRequest(
    DateOnly? PostingDate = null,
    string? ShipmentNo = null,
    string Description = "",
    IReadOnlyList<OrderLineQuantityInput>? Lines = null);

public sealed record InvoiceSalesOrderRequest(
    DateOnly? PostingDate = null,
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null,
    string? InvoiceNo = null,
    string ExternalDocumentNo = "",
    string Description = "",
    IReadOnlyList<OrderLineQuantityInput>? Lines = null);

public sealed record ArApplicationTarget(int InvoiceEntryId, decimal? Amount = null);

public sealed record ApplyCustomerEntriesRequest(
    int PaymentEntryId,
    IReadOnlyList<ArApplicationTarget> Targets,
    DateOnly? PostingDate = null);

public sealed record PostCustomerReceiptRequest(
    int CustomerId,
    int BankAccountId,
    DateOnly PostingDate,
    decimal Amount,
    string Description = "",
    string? DocumentNo = null,
    int? ApplyToInvoiceEntryId = null,
    IReadOnlyList<ArApplicationTarget>? Applications = null);

public sealed record ReverseSalesDocumentRequest(DateOnly? ReversalDate = null, string? ReasonCode = null, bool NegativeReversal = true);

public sealed class SalesService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    public Task<List<CustomerPostingGroup>> ListPostingGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.CustomerPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<CustomerPostingGroup> UpsertPostingGroupAsync(CallerContext caller, UpsertCustomerPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.CustomerPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new CustomerPostingGroup { Code = code }; db.CustomerPostingGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.ReceivablesAccountId = req.ReceivablesAccountId;
            row.SalesRevenueAccountId = req.SalesRevenueAccountId;
            row.PaymentDiscDebitAccountId = req.PaymentDiscDebitAccountId;
            row.PaymentDiscCreditAccountId = req.PaymentDiscCreditAccountId;
            row.PaymentDiscToleranceDebitAccountId = req.PaymentDiscToleranceDebitAccountId;
            row.PaymentDiscToleranceCreditAccountId = req.PaymentDiscToleranceCreditAccountId;
            row.PaymentToleranceDebitAccountId = req.PaymentToleranceDebitAccountId;
            row.PaymentToleranceCreditAccountId = req.PaymentToleranceCreditAccountId;
            row.RoundingAccountId = req.RoundingAccountId;
            row.ServiceChargeAccountId = req.ServiceChargeAccountId;
            row.InterestAccountId = req.InterestAccountId;
            row.AdditionalFeeAccountId = req.AdditionalFeeAccountId;
            row.CurrApplnRoundingDebitAccountId = req.CurrApplnRoundingDebitAccountId;
            row.CurrApplnRoundingCreditAccountId = req.CurrApplnRoundingCreditAccountId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<Customer> GetCustomerAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Customer #{id} not found."), ct);

    public Task<List<Customer>> ListCustomersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.Customers.AsNoTracking().OrderBy(x => x.CustomerNo).ToListAsync(ct), ct);

    public Task<Customer> UpsertCustomerAsync(CallerContext caller, UpsertCustomerRequest req, CancellationToken ct = default)
    {
        var pgCode = Norm(req.PostingGroupCode, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var custNo = string.IsNullOrWhiteSpace(req.CustomerNo)
                ? await FoundationService.AllocateNextNoAsync(db, "CUST", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                : req.CustomerNo.Trim().ToUpperInvariant();

            var row = await db.Customers.FirstOrDefaultAsync(x => x.CustomerNo == custNo, ct);
            if (row == null) { row = new Customer { CustomerNo = custNo, CreatedBy = caller.Email }; db.Customers.Add(row); }
            row.Name = req.Name.Trim();
            row.PostingGroupCode = pgCode;
            row.VatBusGroupCode = string.IsNullOrWhiteSpace(req.VatBusGroupCode) ? "DOMESTIC" : req.VatBusGroupCode.Trim().ToUpperInvariant();
            row.CurrencyCode = string.IsNullOrWhiteSpace(req.CurrencyCode) ? caller.BaseCurrency : req.CurrencyCode.Trim().ToUpperInvariant();
            row.TaxId = req.TaxId.Trim();
            row.Email = req.Email.Trim();
            row.Phone = req.Phone.Trim();
            row.Address = req.Address.Trim();
            row.PaymentTermsDays = Math.Max(0, req.PaymentTermsDays);
            row.CreditLimit = Math.Max(0m, req.CreditLimit);
            row.Blocked = req.Blocked;
            if (req.Name2 != null) row.Name2 = req.Name2.Trim();
            if (req.LocalName != null) row.LocalName = req.LocalName.Trim();
            if (req.LocalAddress != null) row.LocalAddress = req.LocalAddress.Trim();
            if (!string.IsNullOrWhiteSpace(req.Kind)) row.Kind = req.Kind.Trim();
            if (req.Contact != null) row.Contact = req.Contact.Trim();
            if (req.MobilePhoneNo != null) row.MobilePhoneNo = req.MobilePhoneNo.Trim();
            if (req.HomePage != null) row.HomePage = req.HomePage.Trim();
            if (req.TaxBranchCode != null) row.TaxBranchCode = req.TaxBranchCode.Trim();
            if (req.AddressLine2 != null) row.AddressLine2 = req.AddressLine2.Trim();
            if (req.City != null) row.City = req.City.Trim();
            if (req.CountryCode != null) row.CountryCode = req.CountryCode.Trim().ToUpperInvariant();
            if (req.PostalCode != null) row.PostalCode = req.PostalCode.Trim();
            if (req.DefaultPaymentMethodCode != null) row.DefaultPaymentMethodCode = req.DefaultPaymentMethodCode.Trim().ToUpperInvariant();
            if (req.SalespersonCode != null) row.SalespersonCode = req.SalespersonCode.Trim().ToUpperInvariant();
            if (req.LanguageCode != null) row.LanguageCode = req.LanguageCode.Trim();
            if (req.PricesIncludingVat.HasValue) row.PricesIncludingVat = req.PricesIncludingVat.Value;
            if (!string.IsNullOrWhiteSpace(req.ApplicationMethod)) row.ApplicationMethod = req.ApplicationMethod.Trim();
            if (req.ReminderTermsCode != null) row.ReminderTermsCode = req.ReminderTermsCode.Trim().ToUpperInvariant();
            if (req.FinanceChargeTermsCode != null) row.FinanceChargeTermsCode = req.FinanceChargeTermsCode.Trim().ToUpperInvariant();
            if (req.CustomerPriceGroupCode != null) row.CustomerPriceGroupCode = req.CustomerPriceGroupCode.Trim().ToUpperInvariant();
            if (req.CustomerDiscountGroupCode != null) row.CustomerDiscountGroupCode = req.CustomerDiscountGroupCode.Trim().ToUpperInvariant();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<SalesDocument> GetDocumentAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.SalesDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Sales document #{id} not found."), ct);

    public Task DeleteDraftDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var doc = await db.SalesDocuments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            doc.EnsureDraft();
            db.SalesDocuments.Remove(doc);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<SalesDocument>> ListDocumentsAsync(CallerContext caller, int? customerId = null, SalesDocStatus? status = null, SalesDocType? docType = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.SalesDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (customerId.HasValue) q = q.Where(x => x.CustomerId == customerId.Value);
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            if (docType.HasValue) q = q.Where(x => x.DocumentType == docType.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(200).ToListAsync(ct);
        }, ct);

    public Task<List<SalesShipment>> ListShipmentsAsync(CallerContext caller, int? orderId = null, int? customerId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.SalesShipments.AsNoTracking().Include(x => x.Lines).AsQueryable();
            if (orderId.HasValue) q = q.Where(x => x.OrderId == orderId.Value);
            if (customerId.HasValue) q = q.Where(x => x.CustomerId == customerId.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(200).ToListAsync(ct);
        }, ct);

    public Task<List<CustLedgerEntry>> ListCustomerEntriesAsync(CallerContext caller, int? customerId = null, bool openOnly = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.CustLedgerEntries.AsNoTracking().AsQueryable();
            if (customerId.HasValue) q = q.Where(x => x.CustomerId == customerId.Value);
            if (openOnly) q = q.Where(x => x.Open && !x.Reversed);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<CustApplicationEntry>> ListApplicationsAsync(CallerContext caller, int? customerId = null, int? entryId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.CustApplicationEntries.AsNoTracking().AsQueryable();
            if (entryId.HasValue)
                q = q.Where(x => x.InvoiceEntryId == entryId.Value || x.PaymentEntryId == entryId.Value);
            if (customerId.HasValue)
            {
                var ids = await db.CustLedgerEntries.AsNoTracking()
                    .Where(x => x.CustomerId == customerId.Value)
                    .Select(x => x.Id)
                    .ToListAsync(ct);
                q = q.Where(x => ids.Contains(x.InvoiceEntryId) || ids.Contains(x.PaymentEntryId));
            }
            return await q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(500).ToListAsync(ct);
        }, ct);

    public Task<SalesDocument> CreateDocumentAsync(CallerContext caller, CreateSalesDocumentRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0)
            throw new ValidationDomainException("At least one sales document line is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{req.CustomerId} not found.");
            if (cust.Blocked)
                throw new ValidationDomainException($"Customer '{cust.CustomerNo}' is blocked.");

            var series = req.DocumentType switch
            {
                SalesDocType.Order => "S-ORD",
                SalesDocType.CreditMemo => "S-CM",
                _ => "S-INV"
            };
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, series, req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var doc = new SalesDocument
            {
                DocumentNo = docNo,
                DocumentType = req.DocumentType,
                CustomerId = cust.Id,
                PostingDate = req.PostingDate,
                DocumentDate = req.DocumentDate ?? req.PostingDate,
                DueDate = req.DueDate ?? req.PostingDate.AddDays(cust.PaymentTermsDays),
                ExternalDocumentNo = req.ExternalDocumentNo.Trim(),
                CurrencyCode = cust.CurrencyCode,
                PricesIncludeTax = req.PricesIncludeTax,
                Description = req.Description.Trim(),
                Status = SalesDocStatus.Draft,
                CreatedBy = caller.Email
            };

            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                var rawAmt = Math.Round(l.Quantity * l.UnitPrice, 2, MidpointRounding.ToEven);
                doc.Lines.Add(new SalesDocumentLine
                {
                    LineNo = lineNo,
                    LineType = l.LineType,
                    GlAccountId = l.GlAccountId,
                    ItemId = l.ItemId,
                    LocationCode = l.LocationCode.Trim().ToUpperInvariant(),
                    LotNo = l.LotNo.Trim(),
                    SerialNo = l.SerialNo.Trim(),
                    Description = l.Description.Trim(),
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    VatProdGroupCode = l.VatProdGroupCode.Trim().ToUpperInvariant(),
                    LineNetAmount = rawAmt,
                    LineTaxAmount = 0m,
                    LineGrossAmount = rawAmt
                });
                lineNo += 10;
            }
            doc.NetAmount = doc.Lines.Sum(x => x.LineNetAmount);
            doc.GrossAmount = doc.NetAmount;

            db.SalesDocuments.Add(doc);
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);
    }

    /// <summary>
    /// Ships inventory lines on a Sales Order (supports partial shipments), posting outbound inventory and COGS atomically.
    /// </summary>
    public Task<SalesShipment> ShipOrderAsync(CallerContext caller, int orderId, ShipSalesOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            _ = await LoadRequiredSalesSetupAsync(db, requireTrade: true, ct);
            var order = await db.SalesDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == orderId, ct)
                ?? throw new NotFoundDomainException($"Sales order #{orderId} not found.");
            if (order.DocumentType != SalesDocType.Order)
                throw new ValidationDomainException($"Sales document '{order.DocumentNo}' is not a Sales Order.");
            if (order.Status is not (SalesDocStatus.Draft or SalesDocStatus.PartiallyFulfilled))
                throw new ConflictDomainException($"Sales order '{order.DocumentNo}' cannot be shipped in status '{order.Status}'.");

            var qtyOverrides = req.Lines?.ToDictionary(x => x.OrderLineId, x => x.Quantity);
            var postDate = req.PostingDate ?? order.PostingDate;
            var shipNo = string.IsNullOrWhiteSpace(req.ShipmentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "S-SHP", postDate, ct)
                : req.ShipmentNo.Trim();

            var postingLines = new List<PostingLineInput>();
            var createdIles = new List<ItemLedgerEntry>();
            var shipmentLines = new List<SalesShipmentLine>();
            var nextGlLine = 10;

            foreach (var line in order.Lines)
            {
                var remaining = line.Quantity - line.QuantityShipped;
                if (remaining <= 0m) continue;

                decimal qtyToShip;
                if (qtyOverrides != null)
                {
                    if (!qtyOverrides.TryGetValue(line.Id, out qtyToShip) || qtyToShip <= 0m) continue;
                }
                else
                {
                    qtyToShip = remaining;
                }

                if (qtyToShip > remaining)
                    throw new ValidationDomainException($"Line {line.LineNo} cannot ship {qtyToShip}; only {remaining} remaining.");

                int? ileId = null;
                if (line.LineType == SalesLineType.Item)
                {
                    if (!line.ItemId.HasValue)
                        throw new ValidationDomainException($"Sales order line {line.LineNo} is of type Item but has no ItemId.");
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == line.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{line.ItemId.Value} not found.");
                    if (itemRow.Blocked)
                        throw new ValidationDomainException($"Item '{itemRow.ItemNo}' is blocked.");

                    if (itemRow.Type == ItemType.Inventory)
                    {
                        var loc = Norm(line.LocationCode, $"Sales order line {line.LineNo} location code");
                        var (invItem, invSetup) = await InventoryService.LoadItemAndSetupAsync(db, itemRow.Id, loc, ct);
                        var invDesc = string.IsNullOrWhiteSpace(line.Description) ? $"Ship {invItem.ItemNo} ({order.DocumentNo})" : line.Description;
                        var outIle = await InventoryService.PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, postDate, ItemLedgerEntryType.Sale,
                            shipNo, invDesc, qtyToShip, invSetup.CogsAccountId,
                            SalesAmount: Math.Round(qtyToShip * line.UnitPrice, 2, MidpointRounding.ToEven),
                            line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdIles.Add(outIle);
                        ileId = outIle.Id;

                        var cogsAmt = Math.Abs(await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == outIle.Id)
                            .SumAsync(v => v.CostAmountActual, ct));
                        if (cogsAmt != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.CogsAccountId, postDate, postDate, shipNo,
                                cogsAmt, $"COGS {invItem.ItemNo} ({order.DocumentNo})", ExternalDocumentNo: order.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.InventoryAccountId, postDate, postDate, shipNo,
                                -cogsAmt, $"Inventory {invItem.ItemNo} ({order.DocumentNo})", ExternalDocumentNo: order.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                }

                line.QuantityShipped += qtyToShip;
                shipmentLines.Add(new SalesShipmentLine
                {
                    OrderLineId = line.Id,
                    ItemId = line.ItemId,
                    LocationCode = line.LocationCode,
                    LotNo = line.LotNo,
                    SerialNo = line.SerialNo,
                    Quantity = qtyToShip,
                    QuantityInvoiced = 0m,
                    ItemLedgerEntryId = ileId
                });
            }

            if (shipmentLines.Count == 0)
                throw new ValidationDomainException($"Sales order '{order.DocumentNo}' has no remaining quantity to ship.");

            int? txNo = null;
            if (postingLines.Count > 0)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);
                txNo = posted.TransactionNo;
                if (createdIles.Count > 0)
                {
                    var ileIds = createdIles.Select(x => x.Id).ToList();
                    foreach (var ile in createdIles) ile.TransactionNo = txNo;
                    var ves = await db.ItemValueEntries.Where(x => ileIds.Contains(x.ItemLedgerEntryId)).ToListAsync(ct);
                    foreach (var ve in ves) ve.TransactionNo = txNo;
                }
            }

            var shipment = new SalesShipment
            {
                ShipmentNo = shipNo,
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                PostingDate = postDate,
                TransactionNo = txNo,
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Shipment for {order.DocumentNo}" : req.Description.Trim(),
                CreatedBy = caller.Email,
                Lines = shipmentLines
            };
            db.SalesShipments.Add(shipment);

            order.Status = order.Lines.All(l => l.QuantityShipped >= l.Quantity && l.QuantityInvoiced >= l.Quantity)
                ? SalesDocStatus.Posted
                : SalesDocStatus.PartiallyFulfilled;
            order.Version++;

            await db.SaveChangesAsync(ct);
            return shipment;
        }, ct);
    }

    /// <summary>
    /// Invoices shipped (or non-inventory) lines on a Sales Order (3-way matching: Order -> Shipment -> Invoice).
    /// Posts Revenue, VAT, and AR without re-posting COGS/Inventory already recorded on Shipment.
    /// </summary>
    public Task<SalesDocument> InvoiceOrderAsync(CallerContext caller, int orderId, InvoiceSalesOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var salesSetup = await LoadRequiredSalesSetupAsync(db, requireTrade: true, ct);
            var order = await db.SalesDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == orderId, ct)
                ?? throw new NotFoundDomainException($"Sales order #{orderId} not found.");
            if (order.DocumentType != SalesDocType.Order)
                throw new ValidationDomainException($"Sales document '{order.DocumentNo}' is not a Sales Order.");
            if (order.Status is not (SalesDocStatus.Draft or SalesDocStatus.PartiallyFulfilled))
                throw new ConflictDomainException($"Sales order '{order.DocumentNo}' cannot be invoiced in status '{order.Status}'.");

            var cust = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == order.CustomerId, ct);
            var pg = await db.CustomerPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");

            var postDate = req.PostingDate ?? order.PostingDate;
            var docDate = req.DocumentDate ?? postDate;
            var dueDate = req.DueDate ?? postDate.AddDays(cust.PaymentTermsDays);
            var invNo = string.IsNullOrWhiteSpace(req.InvoiceNo)
                ? await FoundationService.AllocateNextNoAsync(db, "S-INV", postDate, ct)
                : req.InvoiceNo.Trim();
            var extDocNo = string.IsNullOrWhiteSpace(req.ExternalDocumentNo) ? order.ExternalDocumentNo : req.ExternalDocumentNo.Trim();
            if (salesSetup.ExtDocNoMandatory && string.IsNullOrWhiteSpace(extDocNo))
                throw new ValidationDomainException("External Document No. is mandatory per Sales & Receivables Setup.");
            var qtyOverrides = req.Lines?.ToDictionary(x => x.OrderLineId, x => x.Quantity);

            var openShipLines = await db.SalesShipmentLines
                .Where(s => s.Quantity > s.QuantityInvoiced && order.Lines.Select(l => l.Id).Contains(s.OrderLineId))
                .OrderBy(s => s.Id)
                .ToListAsync(ct);

            var invDoc = new SalesDocument
            {
                DocumentNo = invNo,
                DocumentType = SalesDocType.Invoice,
                SourceOrderId = order.Id,
                CustomerId = cust.Id,
                PostingDate = postDate,
                DocumentDate = docDate,
                DueDate = dueDate,
                ExternalDocumentNo = extDocNo,
                CurrencyCode = order.CurrencyCode,
                PricesIncludeTax = order.PricesIncludeTax,
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Invoice for {order.DocumentNo}" : req.Description.Trim(),
                Status = SalesDocStatus.Posted,
                CreatedBy = caller.Email,
                PostedBy = caller.Email,
                PostedAt = DateTimeOffset.UtcNow
            };

            var postingLines = new List<PostingLineInput>();
            var taxEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var nextGlLine = 10;
            var invLineNo = 10;
            var totalNet = 0m;
            var totalTax = 0m;

            foreach (var oLine in order.Lines)
            {
                bool isInventoryItem = false;
                if (oLine.LineType == SalesLineType.Item && oLine.ItemId.HasValue)
                {
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == oLine.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{oLine.ItemId.Value} not found.");
                    isInventoryItem = itemRow.Type == ItemType.Inventory;
                    if (string.IsNullOrWhiteSpace(oLine.VatProdGroupCode) && !string.IsNullOrWhiteSpace(itemRow.VatProdGroupCode))
                        oLine.VatProdGroupCode = itemRow.VatProdGroupCode;
                }

                var maxInvoiceable = isInventoryItem
                    ? oLine.QuantityShipped - oLine.QuantityInvoiced
                    : oLine.Quantity - oLine.QuantityInvoiced;

                decimal qtyToInv;
                if (qtyOverrides != null)
                {
                    if (!qtyOverrides.TryGetValue(oLine.Id, out qtyToInv) || qtyToInv <= 0m) continue;
                }
                else
                {
                    if (maxInvoiceable <= 0m) continue;
                    qtyToInv = maxInvoiceable;
                }

                if (qtyToInv > maxInvoiceable)
                    throw new ValidationDomainException(
                        isInventoryItem
                            ? $"Order line {oLine.LineNo} cannot invoice {qtyToInv}; only {maxInvoiceable} shipped-not-invoiced."
                            : $"Order line {oLine.LineNo} cannot invoice {qtyToInv}; only {maxInvoiceable} remaining.");

                var revenueAcctId = oLine.GlAccountId ?? pg.SalesRevenueAccountId
                    ?? throw new ValidationDomainException($"Sales order line {oLine.LineNo} has no G/L account and posting group '{pg.Code}' has no default revenue account.");

                var rawAmt = qtyToInv * oLine.UnitPrice;
                var calc = await CalculateTaxAsync(db, cust.VatBusGroupCode, oLine.VatProdGroupCode, rawAmt, order.PricesIncludeTax, ct);

                invDoc.Lines.Add(new SalesDocumentLine
                {
                    LineNo = invLineNo,
                    LineType = oLine.LineType,
                    GlAccountId = oLine.GlAccountId,
                    ItemId = oLine.ItemId,
                    LocationCode = oLine.LocationCode,
                    LotNo = oLine.LotNo,
                    SerialNo = oLine.SerialNo,
                    Description = oLine.Description,
                    Quantity = qtyToInv,
                    QuantityShipped = isInventoryItem ? qtyToInv : 0m,
                    QuantityInvoiced = qtyToInv,
                    UnitPrice = oLine.UnitPrice,
                    VatProdGroupCode = oLine.VatProdGroupCode,
                    LineNetAmount = calc.NetAmount,
                    LineTaxAmount = calc.TotalTaxAmount,
                    LineGrossAmount = calc.GrossAmount
                });
                invLineNo += 10;

                totalNet += calc.NetAmount;
                totalTax += calc.TotalTaxAmount;

                postingLines.Add(new PostingLineInput(nextGlLine, revenueAcctId, postDate, docDate, invNo,
                    -calc.NetAmount, oLine.Description, ExternalDocumentNo: extDocNo, SourceCode: "SALES", SystemCreated: true));
                nextGlLine += 10;

                foreach (var tx in calc.Taxes)
                {
                    foreach (var leg in tx.Legs)
                    {
                        var taxAcct = leg.AccountSource == TaxAccountSource.LineAccount ? revenueAcctId : leg.AccountId!.Value;
                        postingLines.Add(new PostingLineInput(nextGlLine, taxAcct, postDate, docDate, invNo,
                            -leg.Amount, $"{tx.TaxTypeCode} ({invNo})", ExternalDocumentNo: extDocNo, SourceCode: "SALES", SystemCreated: true));
                        nextGlLine += 10;
                    }
                    if (tx.InRegister && tx.Kind == TaxKind.Vat)
                        taxEntriesToAdd.Add((tx, oLine.VatProdGroupCode));
                }

                // Allocate invoiced quantity against open shipment lines FIFO
                var remToAlloc = qtyToInv;
                foreach (var sl in openShipLines.Where(s => s.OrderLineId == oLine.Id && s.Quantity > s.QuantityInvoiced))
                {
                    if (remToAlloc <= 0m) break;
                    var take = Math.Min(remToAlloc, sl.Quantity - sl.QuantityInvoiced);
                    sl.QuantityInvoiced += take;
                    remToAlloc -= take;
                }

                oLine.QuantityInvoiced += qtyToInv;
            }

            if (invDoc.Lines.Count == 0)
                throw new ValidationDomainException($"Sales order '{order.DocumentNo}' has no shipped/remaining quantity ready to invoice.");

            var gross = totalNet + totalTax;
            await EnforceCreditLimitAsync(db, salesSetup, cust, gross, ct);
            postingLines.Add(new PostingLineInput(nextGlLine, pg.ReceivablesAccountId, postDate, docDate, invNo,
                gross, invDoc.Description, ExternalDocumentNo: extDocNo, SourceCode: "SALES", SystemCreated: true));

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            invDoc.NetAmount = totalNet;
            invDoc.TaxAmount = totalTax;
            invDoc.GrossAmount = gross;
            invDoc.TransactionNo = posted.TransactionNo;
            invDoc.Version = 1;
            db.SalesDocuments.Add(invDoc);

            var custEntryNo = await GlPostingEngine.NextSequenceAsync(db, "cust_entry_no", 1, ct);
            db.CustLedgerEntries.Add(new CustLedgerEntry
            {
                EntryNo = custEntryNo,
                TransactionNo = posted.TransactionNo,
                CustomerId = cust.Id,
                PostingDate = postDate,
                DocumentDate = docDate,
                DueDate = dueDate,
                DocumentType = CustLedgerDocType.Invoice,
                DocumentNo = invNo,
                ExternalDocumentNo = extDocNo,
                Description = invDoc.Description,
                CurrencyCode = invDoc.CurrencyCode,
                Amount = gross,
                RemainingAmount = gross,
                Open = true,
                CreatedBy = caller.Email
            });

            if (taxEntriesToAdd.Count > 0)
            {
                var vatSeq = await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", taxEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in taxEntriesToAdd)
                {
                    db.VatEntries.Add(new VatEntry
                    {
                        EntryNo = vatSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = postDate,
                        VatDate = docDate,
                        DocumentNo = invNo,
                        Type = TaxEntryType.Sale,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = cust.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = tx.BaseAmount,
                        VatAmount = tx.TaxAmount,
                        Unrealized = tx.Unrealized,
                        CreatedBy = caller.Email
                    });
                }
            }

            order.Status = order.Lines.All(l => l.QuantityInvoiced >= l.Quantity && (l.LineType != SalesLineType.Item || l.QuantityShipped >= l.Quantity))
                ? SalesDocStatus.Posted
                : SalesDocStatus.PartiallyFulfilled;
            order.Version++;

            await db.SaveChangesAsync(ct);
            return invDoc;
        }, ct);
    }

    public Task<SalesDocument> PostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewPostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Posted, ct);
    }

    private async Task<(SalesDocument Doc, PostedBatchResult Posted)> PostDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, CancellationToken ct)
    {
            var salesSetup = await LoadRequiredSalesSetupAsync(db, requireTrade: true, ct);
            var doc = await db.SalesDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            if (doc.DocumentType == SalesDocType.Order)
                throw new ValidationDomainException($"Sales order '{doc.DocumentNo}' must be fulfilled using Ship and Invoice actions.");
            doc.EnsureDraft();
            if (salesSetup.ExtDocNoMandatory && string.IsNullOrWhiteSpace(doc.ExternalDocumentNo))
                throw new ValidationDomainException("External Document No. is mandatory per Sales & Receivables Setup.");

            var cust = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == doc.CustomerId, ct);
            var pg = await db.CustomerPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");

            var sign = doc.DocumentType == SalesDocType.Invoice ? 1m : -1m;
            var postingLines = new List<PostingLineInput>();
            var taxEntriesToAdd = new List<(ComputedTaxLine Tax, string ProdCode)>();
            var createdInventoryEntries = new List<ItemLedgerEntry>();
            var nextGlLine = 10;
            var totalNet = 0m;
            var totalTax = 0m;

            foreach (var line in doc.Lines)
            {
                Item? invItem = null;
                InventoryPostingSetup? invSetup = null;

                if (line.LineType == SalesLineType.Item)
                {
                    if (!line.ItemId.HasValue)
                        throw new ValidationDomainException($"Sales line {line.LineNo} is of type Item but has no ItemId.");
                    var itemRow = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == line.ItemId.Value, ct)
                        ?? throw new NotFoundDomainException($"Item #{line.ItemId.Value} not found.");
                    if (itemRow.Blocked)
                        throw new ValidationDomainException($"Item '{itemRow.ItemNo}' is blocked.");
                    if (string.IsNullOrWhiteSpace(line.VatProdGroupCode) && !string.IsNullOrWhiteSpace(itemRow.VatProdGroupCode))
                        line.VatProdGroupCode = itemRow.VatProdGroupCode;

                    if (itemRow.Type == ItemType.Inventory)
                    {
                        var loc = Norm(line.LocationCode, $"Sales line {line.LineNo} location code");
                        (invItem, invSetup) = await InventoryService.LoadItemAndSetupAsync(db, itemRow.Id, loc, ct);
                    }
                }

                var revenueAcctId = line.GlAccountId ?? pg.SalesRevenueAccountId
                    ?? throw new ValidationDomainException($"Sales line {line.LineNo} has no G/L account and posting group '{pg.Code}' has no default revenue account.");

                var rawAmt = line.Quantity * line.UnitPrice;
                var calc = await CalculateTaxAsync(db, cust.VatBusGroupCode, line.VatProdGroupCode, rawAmt, doc.PricesIncludeTax, ct);

                line.LineNetAmount = calc.NetAmount;
                line.LineTaxAmount = calc.TotalTaxAmount;
                line.LineGrossAmount = calc.GrossAmount;
                line.QuantityInvoiced = line.Quantity;
                totalNet += calc.NetAmount;
                totalTax += calc.TotalTaxAmount;

                postingLines.Add(new PostingLineInput(nextGlLine, revenueAcctId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                    -sign * calc.NetAmount, line.Description, ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                nextGlLine += 10;

                foreach (var tx in calc.Taxes)
                {
                    foreach (var leg in tx.Legs)
                    {
                        var taxAcct = leg.AccountSource == TaxAccountSource.LineAccount ? revenueAcctId : leg.AccountId!.Value;
                        postingLines.Add(new PostingLineInput(nextGlLine, taxAcct, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                            -sign * leg.Amount, $"{tx.TaxTypeCode} ({doc.DocumentNo})", ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                        nextGlLine += 10;
                    }
                    if (tx.InRegister && tx.Kind == TaxKind.Vat)
                        taxEntriesToAdd.Add((tx, line.VatProdGroupCode));
                }

                if (invItem != null && invSetup != null && line.Quantity > 0m)
                {
                    line.QuantityShipped = line.Quantity;
                    var invDesc = string.IsNullOrWhiteSpace(line.Description) ? $"{doc.DocumentType} {invItem.ItemNo}" : line.Description;
                    if (doc.DocumentType == SalesDocType.Invoice)
                    {
                        var outIle = await InventoryService.PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, doc.PostingDate, ItemLedgerEntryType.Sale,
                            doc.DocumentNo, invDesc, line.Quantity, invSetup.CogsAccountId, SalesAmount: calc.NetAmount,
                            line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdInventoryEntries.Add(outIle);

                        var cogsAmt = Math.Abs(await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == outIle.Id)
                            .SumAsync(v => v.CostAmountActual, ct));
                        if (cogsAmt != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.CogsAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                cogsAmt, $"COGS {invItem.ItemNo}", ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.InventoryAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                -cogsAmt, $"Inventory {invItem.ItemNo}", ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                    else
                    {
                        var agg = await db.ItemValueEntries.AsNoTracking()
                            .Where(x => x.ItemId == invItem.Id && x.LocationCode == invSetup.LocationCode)
                            .GroupBy(x => x.ItemId)
                            .Select(g => new { Qty = g.Sum(x => x.ValuedQuantity), Val = g.Sum(x => x.CostAmountActual + x.CostAmountExpected) })
                            .FirstOrDefaultAsync(ct);
                        var returnUnitCost = agg != null && agg.Qty > 0m ? agg.Val / agg.Qty : invItem.StandardCost;

                        var inIle = await InventoryService.PostInboundCoreAsync(db, caller, new InboundPostingInput(
                            invItem, invSetup, invSetup.LocationCode, doc.PostingDate, ItemLedgerEntryType.Sale,
                            doc.DocumentNo, invDesc, line.Quantity, returnUnitCost, invSetup.CogsAccountId,
                            ExpectedCost: false, line.LotNo, line.SerialNo, PostToGl: false), ct);
                        createdInventoryEntries.Add(inIle);

                        var returnCost = await db.ItemValueEntries.AsNoTracking()
                            .Where(v => v.ItemLedgerEntryId == inIle.Id)
                            .SumAsync(v => v.CostAmountActual, ct);
                        if (returnCost != 0m)
                        {
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.InventoryAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                returnCost, $"Sales return {invItem.ItemNo}", ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                            postingLines.Add(new PostingLineInput(nextGlLine, invSetup.CogsAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                                -returnCost, $"COGS return {invItem.ItemNo}", ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));
                            nextGlLine += 10;
                        }
                    }
                }
            }

            var gross = totalNet + totalTax;
            if (doc.DocumentType == SalesDocType.Invoice)
                await EnforceCreditLimitAsync(db, salesSetup, cust, gross, ct);
            var arSigned = sign * gross;
            var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            var isForeign = !string.IsNullOrWhiteSpace(doc.CurrencyCode)
                && !string.Equals(doc.CurrencyCode, caller.BaseCurrency, StringComparison.OrdinalIgnoreCase);
            var arSignedLcy = isForeign
                ? await CurrencyService.ConvertToLcyAsync(db, doc.CurrencyCode, arSigned, doc.PostingDate, new RoundingPrecision(glSetup.AmountRoundingPrecision), ct)
                : arSigned;
            if (isForeign)
            {
                decimal fxCreditSum = 0m;
                for (int i = 0; i < postingLines.Count; i++)
                {
                    var pl = postingLines[i];
                    if (pl.SourceCode == "SALES" && pl.SystemCreated && pl.Description.StartsWith("COGS", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var lcyAmt = await CurrencyService.ConvertToLcyAsync(db, doc.CurrencyCode, pl.Amount, doc.PostingDate, new RoundingPrecision(glSetup.AmountRoundingPrecision), ct);
                    postingLines[i] = pl with { Amount = lcyAmt };
                    fxCreditSum += lcyAmt;
                }
                if (fxCreditSum + arSignedLcy != 0m && postingLines.Count > 0)
                    postingLines[0] = postingLines[0] with { Amount = postingLines[0].Amount - (fxCreditSum + arSignedLcy) };
            }
            postingLines.Add(new PostingLineInput(nextGlLine, pg.ReceivablesAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo,
                arSignedLcy, string.IsNullOrWhiteSpace(doc.Description) ? $"{doc.DocumentType} {cust.Name}" : doc.Description,
                ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "SALES", SystemCreated: true));

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            if (createdInventoryEntries.Count > 0)
            {
                var ileIds = createdInventoryEntries.Select(x => x.Id).ToList();
                foreach (var ile in createdInventoryEntries) ile.TransactionNo = posted.TransactionNo;
                var ves = await db.ItemValueEntries.Where(x => ileIds.Contains(x.ItemLedgerEntryId)).ToListAsync(ct);
                foreach (var ve in ves) ve.TransactionNo = posted.TransactionNo;
            }

            var custEntryNo = await GlPostingEngine.NextSequenceAsync(db, "cust_entry_no", 1, ct);
            db.CustLedgerEntries.Add(new CustLedgerEntry
            {
                EntryNo = custEntryNo,
                TransactionNo = posted.TransactionNo,
                CustomerId = cust.Id,
                PostingDate = doc.PostingDate,
                DocumentDate = doc.DocumentDate,
                DueDate = doc.DueDate,
                DocumentType = doc.DocumentType == SalesDocType.Invoice ? CustLedgerDocType.Invoice : CustLedgerDocType.CreditMemo,
                DocumentNo = doc.DocumentNo,
                ExternalDocumentNo = doc.ExternalDocumentNo,
                Description = doc.Description,
                CurrencyCode = doc.CurrencyCode,
                Amount = arSignedLcy,
                RemainingAmount = arSignedLcy,
                Open = true,
                CreatedBy = caller.Email
            });

            if (taxEntriesToAdd.Count > 0)
            {
                var vatSeq = await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", taxEntriesToAdd.Count, ct);
                foreach (var (tx, prodCode) in taxEntriesToAdd)
                {
                    db.VatEntries.Add(new VatEntry
                    {
                        EntryNo = vatSeq++,
                        TransactionNo = posted.TransactionNo,
                        PostingDate = doc.PostingDate,
                        VatDate = doc.DocumentDate,
                        DocumentNo = doc.DocumentNo,
                        Type = TaxEntryType.Sale,
                        TaxTypeCode = tx.TaxTypeCode,
                        BusCode = cust.VatBusGroupCode,
                        ProdCode = prodCode,
                        BaseAmount = sign * tx.BaseAmount,
                        VatAmount = sign * tx.TaxAmount,
                        Unrealized = tx.Unrealized,
                        CreatedBy = caller.Email
                    });
                }
            }

            doc.NetAmount = totalNet;
            doc.TaxAmount = totalTax;
            doc.GrossAmount = gross;
            doc.MarkPosted(posted.TransactionNo, caller.Email);

            await db.SaveChangesAsync(ct);
            return (doc, posted);
    }

    public Task<SalesDocument> ReverseDocumentAsync(CallerContext caller, int id, ReverseSalesDocumentRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewReverseDocumentAsync(CallerContext caller, int id, ReverseSalesDocumentRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Reversed, ct);
    }

    private async Task<(SalesDocument Doc, PostedBatchResult Reversed)> ReverseDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, ReverseSalesDocumentRequest req, CancellationToken ct)
    {
            var doc = await db.SalesDocuments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales document #{id} not found.");
            var origTxNo = doc.EnsurePostedForReversal();

            var custEntries = await db.CustLedgerEntries.Where(x => x.TransactionNo == origTxNo).ToListAsync(ct);
            foreach (var ce in custEntries) ce.EnsureUnapplied(doc.DocumentNo);

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, origTxNo, req.ReversalDate, req.ReasonCode, ct, req.NegativeReversal);
            var revDate = req.ReversalDate ?? doc.PostingDate;

            await InventoryService.ReverseEntriesInTxAsync(db, caller, origTxNo, rev.TransactionNo, revDate, ct);

            var custRevSeq = custEntries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "cust_entry_no", custEntries.Count, ct) : 0;
            foreach (var ce in custEntries)
                db.CustLedgerEntries.Add(ce.CreateReversal(custRevSeq++, rev.TransactionNo, revDate, caller.Email));

            var vatEntries = await db.VatEntries.Where(x => x.TransactionNo == origTxNo).ToListAsync(ct);
            var vatRevSeq = vatEntries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "vat_entry_no", vatEntries.Count, ct) : 0;
            foreach (var ve in vatEntries)
                db.VatEntries.Add(ve.CreateReversal(vatRevSeq++, rev.TransactionNo, revDate, caller.Email));

            doc.MarkReversed(rev.TransactionNo);

            await db.SaveChangesAsync(ct);
            return (doc, rev);
    }

    public Task<CustLedgerEntry> PostReceiptAsync(CallerContext caller, PostCustomerReceiptRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Receipt amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            _ = await LoadRequiredSalesSetupAsync(db, requireTrade: false, ct);
            var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.CustomerId, ct)
                ?? throw new NotFoundDomainException($"Customer #{req.CustomerId} not found.");
            var cpg = await db.CustomerPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");
            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{req.BankAccountId} not found.");
            var bpg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Bank posting group '{bank.PostingGroupCode}' not found.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "S-RCPT", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Receipt from {cust.Name}" : req.Description.Trim();

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, bpg.GlAccountId, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "SALES", SystemCreated: true),
                new PostingLineInput(20, cpg.ReceivablesAccountId, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "SALES", SystemCreated: true)
            ], ct);

            var bankEntryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
            db.BankLedgerEntries.Add(new BankLedgerEntry
            {
                EntryNo = bankEntryNo, TransactionNo = posted.TransactionNo, BankAccountId = bank.Id,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentType = BankDocumentType.Receipt,
                DocumentNo = docNo, Description = desc, CurrencyCode = bank.CurrencyCode,
                Amount = req.Amount, AmountLcy = req.Amount, RemainingAmount = req.Amount, Open = true, CreatedBy = caller.Email
            });

            var custEntryNo = await GlPostingEngine.NextSequenceAsync(db, "cust_entry_no", 1, ct);
            var rcpt = new CustLedgerEntry
            {
                EntryNo = custEntryNo, TransactionNo = posted.TransactionNo, CustomerId = cust.Id,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentType = CustLedgerDocType.Payment,
                DocumentNo = docNo, Description = desc, CurrencyCode = cust.CurrencyCode,
                Amount = -req.Amount, RemainingAmount = -req.Amount, Open = true, CreatedBy = caller.Email
            };
            db.CustLedgerEntries.Add(rcpt);
            await db.SaveChangesAsync(ct);

            var targets = new List<ArApplicationTarget>();
            if (req.Applications is { Count: > 0 })
                targets.AddRange(req.Applications);
            else if (req.ApplyToInvoiceEntryId.HasValue)
                targets.Add(new ArApplicationTarget(req.ApplyToInvoiceEntryId.Value));

            if (targets.Count > 0)
            {
                await ApplyEntriesInTxAsync(db, caller, rcpt, targets, req.PostingDate, ct);
                await db.SaveChangesAsync(ct);
            }

            return rcpt;
        }, ct);
    }

    public Task<List<CustApplicationEntry>> ApplyCustomerEntriesAsync(CallerContext caller, ApplyCustomerEntriesRequest req, CancellationToken ct = default)
    {
        if (req.Targets.Count == 0)
            throw new ValidationDomainException("At least one target invoice entry is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var credit = await db.CustLedgerEntries.FirstOrDefaultAsync(x => x.Id == req.PaymentEntryId && !x.Reversed, ct)
                ?? throw new NotFoundDomainException($"Customer payment/credit entry #{req.PaymentEntryId} not found.");
            if (!credit.Open || credit.RemainingAmount >= 0m)
                throw new ValidationDomainException($"Customer entry #{credit.EntryNo} has no open credit balance to apply.");

            var postDate = req.PostingDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var created = await ApplyEntriesInTxAsync(db, caller, credit, req.Targets, postDate, ct);
            await db.SaveChangesAsync(ct);
            return created;
        }, ct);
    }

    public Task<CustApplicationEntry> UnapplyCustomerEntryAsync(CallerContext caller, int applicationId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var app = await db.CustApplicationEntries.FirstOrDefaultAsync(x => x.Id == applicationId, ct)
                ?? throw new NotFoundDomainException($"Customer application #{applicationId} not found.");
            if (app.Unapplied)
                throw new ConflictDomainException($"Customer application #{applicationId} is already unapplied.");

            var inv = await db.CustLedgerEntries.FirstAsync(x => x.Id == app.InvoiceEntryId, ct);
            var pmt = await db.CustLedgerEntries.FirstAsync(x => x.Id == app.PaymentEntryId, ct);
            if (inv.Reversed || pmt.Reversed)
                throw new ConflictDomainException("Cannot unapply an application linked to a reversed entry.");

            inv.RemainingAmount += app.AppliedAmount;
            inv.Open = inv.RemainingAmount != 0m;
            pmt.RemainingAmount -= app.AppliedAmount;
            pmt.Open = pmt.RemainingAmount != 0m;

            app.Unapplied = true;
            app.UnappliedAt = DateTimeOffset.UtcNow;
            app.UnappliedBy = caller.Email;

            await db.SaveChangesAsync(ct);
            return app;
        }, ct);
    }

    private static async Task<List<CustApplicationEntry>> ApplyEntriesInTxAsync(
        BookDbContext db,
        CallerContext caller,
        CustLedgerEntry creditEntry,
        IReadOnlyList<ArApplicationTarget> targets,
        DateOnly postingDate,
        CancellationToken ct)
    {
        var created = new List<CustApplicationEntry>();
        foreach (var target in targets)
        {
            var availableCredit = -creditEntry.RemainingAmount;
            if (availableCredit <= 0m) break;

            var inv = await db.CustLedgerEntries.FirstOrDefaultAsync(
                x => x.Id == target.InvoiceEntryId && x.CustomerId == creditEntry.CustomerId && x.Open && !x.Reversed && x.RemainingAmount > 0m, ct)
                ?? throw new NotFoundDomainException($"Open invoice entry #{target.InvoiceEntryId} not found for customer.");

            var requested = target.Amount ?? inv.RemainingAmount;
            if (requested <= 0m)
                throw new ValidationDomainException("Applied amount must be positive.");

            var applyAmt = Math.Min(requested, Math.Min(inv.RemainingAmount, availableCredit));
            if (applyAmt <= 0m) continue;

            inv.RemainingAmount -= applyAmt;
            if (inv.RemainingAmount == 0m) inv.Open = false;
            creditEntry.RemainingAmount += applyAmt;
            if (creditEntry.RemainingAmount == 0m) creditEntry.Open = false;

            var app = new CustApplicationEntry
            {
                InvoiceEntryId = inv.Id,
                PaymentEntryId = creditEntry.Id,
                AppliedAmount = applyAmt,
                PostingDate = postingDate,
                CreatedBy = caller.Email
            };
            db.CustApplicationEntries.Add(app);
            created.Add(app);
        }
        return created;
    }

    private static async Task<SalesModuleSetup> LoadRequiredSalesSetupAsync(BookDbContext db, bool requireTrade, CancellationToken ct)
    {
        var arApSwitch = await db.ModuleSwitches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ModuleKey == "ArAp", ct)
            ?? throw new ConflictDomainException("Module switch 'ArAp' is missing from module_switches; seed Rust setup rows before posting sales/AR.");
        if (!arApSwitch.Enabled)
            throw new ConflictDomainException("AR/AP module is disabled in Module Switches.");

        if (requireTrade)
        {
            var tradeSwitch = await db.ModuleSwitches.AsNoTracking()
                .FirstOrDefaultAsync(x => x.ModuleKey == "Trade", ct)
                ?? throw new ConflictDomainException("Module switch 'Trade' is missing from module_switches; seed Rust setup rows before posting sales documents.");
            if (!tradeSwitch.Enabled)
                throw new ConflictDomainException("Trade module is disabled in Module Switches.");
        }

        return await db.SalesModuleSetups.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new ConflictDomainException("SalesModuleSetup (Id=1) is missing; seed Rust setup rows before posting sales.");
    }

    private static async Task EnforceCreditLimitAsync(BookDbContext db, SalesModuleSetup salesSetup, Customer cust, decimal newInvoiceGross, CancellationToken ct)
    {
        if (cust.CreditLimit <= 0m || newInvoiceGross <= 0m) return;
        if (string.Equals(salesSetup.CreditWarnings, "NoWarning", StringComparison.OrdinalIgnoreCase)) return;
        if (!string.Equals(salesSetup.CreditLimitAction, "Block", StringComparison.OrdinalIgnoreCase)) return;

        var openBalance = await db.CustLedgerEntries.AsNoTracking()
            .Where(x => x.CustomerId == cust.Id && x.Open && !x.Reversed)
            .SumAsync(x => (decimal?)x.RemainingAmount, ct) ?? 0m;

        if (openBalance + newInvoiceGross > cust.CreditLimit)
            throw new ValidationDomainException(
                $"Customer '{cust.CustomerNo}' credit limit ({cust.CreditLimit:F2}) exceeded: open balance {openBalance:F2} + invoice {newInvoiceGross:F2} = {openBalance + newInvoiceGross:F2}.");
    }

    private static async Task<TaxCalculationResult> CalculateTaxAsync(
        BookDbContext db,
        string vatBusCode,
        string vatProdCode,
        decimal rawAmt,
        bool pricesIncludeTax,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vatProdCode))
            return new TaxCalculationResult(rawAmt, pricesIncludeTax, rawAmt, 0m, rawAmt, []);

        var setup = await db.VatPostingSetups.AsNoTracking()
            .Include(x => x.Taxes.OrderBy(t => t.Seq))
            .FirstOrDefaultAsync(x => x.BusCode == vatBusCode && x.ProdCode == vatProdCode, ct);
        if (setup == null || setup.Taxes.Count == 0)
            return new TaxCalculationResult(rawAmt, pricesIncludeTax, rawAmt, 0m, rawAmt, []);

        var codes = setup.Taxes.Select(t => t.TaxTypeCode).ToList();
        var types = await db.TaxTypes.AsNoTracking()
            .Include(x => x.Allocations.OrderBy(a => a.LineNo))
            .Where(x => codes.Contains(x.Code))
            .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);
        var ordered = setup.Taxes.OrderBy(x => x.Seq).Select(t => (types[t.TaxTypeCode], t.AffectsSubsequentBase)).ToList();
        return TaxEngine.Calculate(rawAmt, pricesIncludeTax, TaxDirection.Sales, ordered);
    }
}
