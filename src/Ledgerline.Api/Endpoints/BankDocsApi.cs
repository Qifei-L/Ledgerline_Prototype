using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// Local JSON API for 银行交易 drafts (收款单 / 付款单 / 转账单): only forwards to BankDocsApp.
public static class BankDocsApi
{
    public static void MapBankDocsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- 收款单 / 付款单 ----------
        // Body: { date, bank, currency, description, extDocNo, reasonCode, lines: [{ type: customer|vendor|account, contact, account,
        // amount, description, dept, project }] } (收款单: customer / account lines; 付款单: vendor / account lines).
        foreach (var (path, dir) in new[] { ("/bank-receipts", PaymentDirection.Receipt), ("/bank-payments", PaymentDirection.Payment) })
        {
            api.MapGet(path, (HttpContext http, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PaymentDocs(c, dir)));
            api.MapGet(path + "/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PaymentDoc(c, no)));
            api.MapPost(path, (HttpContext http, PaymentDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SavePaymentDoc(c, dir, null, r)));
            api.MapPut(path + "/{no}", (HttpContext http, string no, PaymentDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SavePaymentDoc(c, dir, no, r)));
            api.MapDelete(path + "/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.DeletePaymentDoc(c, no)));
            api.MapPost(path + "/{no}/post", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PostPaymentDoc(c, no)));
        }

        // ---------- 转账单 ----------
        api.MapGet("/bank-transfers", (HttpContext http, BankDocsApp bank) => ApiExecutor.App(http, c => bank.TransferDocs(c)));
        api.MapGet("/bank-transfers/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.TransferDoc(c, no)));
        api.MapPost("/bank-transfers", (HttpContext http, TransferDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SaveTransferDoc(c, null, r)));
        api.MapPut("/bank-transfers/{no}", (HttpContext http, string no, TransferDocReq r, BankDocsApp bank) => ApiExecutor.App(http, c => bank.SaveTransferDoc(c, no, r)));
        api.MapDelete("/bank-transfers/{no}", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.DeleteTransferDoc(c, no)));
        api.MapPost("/bank-transfers/{no}/post", (HttpContext http, string no, BankDocsApp bank) => ApiExecutor.App(http, c => bank.PostTransferDoc(c, no)));
    }
}
