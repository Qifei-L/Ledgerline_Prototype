using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// Local JSON API for bank transaction drafts (receipt document / payment document / transfer voucher): only forwards to BankDocsApp.
public static class BankDocsApi
{
    public static void MapBankDocsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- Receipt documents / Payment documents ----------
        // Body: { date, bank, currency, description, extDocNo, reasonCode, lines: [{ type: customer|vendor|account, contact, account,
        // amount, description, dept, project }] } (receipt document: customer / account lines; payment document: vendor / account lines).
        foreach (var (path, dir) in new[] { ("/bank-receipts", PaymentDirection.Receipt), ("/bank-payments", PaymentDirection.Payment) })
        {
            api.MapGet(path, (HttpContext http, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PaymentDocs(c, dir)));
            api.MapGet(path + "/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PaymentDoc(c, no)));
            api.MapPost(path, (HttpContext http, PaymentDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SavePaymentDoc(c, dir, null, r)));
            api.MapPut(path + "/{no}", (HttpContext http, string no, PaymentDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SavePaymentDoc(c, dir, no, r)));
            api.MapDelete(path + "/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.DeletePaymentDoc(c, no)));
            api.MapPost(path + "/{no}/post", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PostPaymentDoc(c, no)));
        }

        // ---------- Transfer vouchers ----------
        api.MapGet("/bank-transfers", (HttpContext http, BankDocsApp bank) => ApiExecutor.App(http, c => bank.TransferDocs(c)));
        api.MapGet("/bank-transfers/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.TransferDoc(c, no)));
        api.MapPost("/bank-transfers", (HttpContext http, TransferDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SaveTransferDoc(c, null, r)));
        api.MapPut("/bank-transfers/{no}", (HttpContext http, string no, TransferDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SaveTransferDoc(c, no, r)));
        api.MapDelete("/bank-transfers/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.DeleteTransferDoc(c, no)));
        api.MapPost("/bank-transfers/{no}/post", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PostTransferDoc(c, no)));
    }
}
