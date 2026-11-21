namespace Ledgerline.Prototypes.GeneralLedger;

// Companies for the desktop shell and its AI 助手 (Slint/src/main.rs, Slint/src/ai.rs); opening one: UiWriteCompanies.cs.
//   source companies         every company (Demo/Companies.cs): code, name, country, currency, amountDecimals, open, created
public static partial class UiData
{
    public static void RegisterCompanies()
    {
        Sources["companies"] = (gl, q) => List(Demo.Companies.All.Select(c => R(("code", c.Code), ("name", c.Name), ("country", c.Country),
            ("currency", c.Currency), ("amountDecimals", c.Decimals), ("open", c.Code == gl.Company.Code),
            ("created", c.Code == gl.Company.Code || Demo.Companies.Exists(c.Code)))), q, ["code", "name"]);
    }
}
