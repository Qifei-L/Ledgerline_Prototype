namespace Ledgerline.Prototypes.GeneralLedger;

// run company-open { code }: save the open book, open (or create) that company's book (the desktop shell's company switch).
public static partial class UiData
{
    public static void RegisterCompaniesWrites()
    {
        UiWrite.Runs["company-open"] = (gl, r) =>
        {
            var code = r.Params.Str("code") is { Length: > 0 } c ? c : throw new UiFieldException("code", "请指定公司代码（code）");
            gl.OpenCompany(code);
            return new { message = $"已打开 {gl.Company.Name}", code = gl.Company.Code, name = gl.Company.Name };
        };
    }
}
