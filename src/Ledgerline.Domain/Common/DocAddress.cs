using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Domain.GeneralLedger;

/// 单据上的地址（收货地址、开票地址 / 供应商地址）：按明细分栏存的一份快照。选地址时从往来方卡片或仓库抄过来，可以在单据上逐栏改；
/// 之后卡片上的地址再变，单据上的不跟着变。对过账没有影响。
/// 以前单据上的地址是一段文字：读到旧数据（JSON 里是字符串）时按行拆进各栏（DocAddressJsonConverter）。
[JsonConverter(typeof(DocAddressJsonConverter))]
public sealed record DocAddress(string Name = "", string Address = "", string Address2 = "", string PostCode = "", string City = "",
    string County = "", string Country = "", string Contact = "", string Phone = "")
{
    /// 各栏都空 = 没有地址。
    public bool IsBlank => new[] { Name, Address, Address2, PostCode, City, County, Country, Contact, Phone }.All(string.IsNullOrWhiteSpace);

    /// 各栏去掉首尾空格；都空 = null。
    public DocAddress? Clean()
    {
        static string T(string? s) => s?.Trim() ?? "";
        var a = new DocAddress(T(Name), T(Address), T(Address2), T(PostCode), T(City), T(County), T(Country), T(Contact), T(Phone));
        return a.IsBlank ? null : a;
    }

    /// 排成几行的地址（显示、打印用）：名称；地址 1；地址 2；邮编 城市 省 国家；联系人 电话。空的行不出。
    public IReadOnlyList<string> Lines() => new[]
    {
        Name, Address, Address2,
        string.Join(" ", new[] { PostCode, City, County, Country }.Where(s => !string.IsNullOrWhiteSpace(s))),
        string.Join(" ", new[] { Contact, Phone }.Where(s => !string.IsNullOrWhiteSpace(s)))
    }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

    /// 一段文字（多行）；修改记录里也用它。
    public override string ToString() => string.Join("\n", Lines());
}

/// DocAddress 的 JSON：写成对象；读时对象、或旧数据的一段文字（第一行名称，第二、三行地址，其余并进地址 2）都认。
public sealed class DocAddressJsonConverter : JsonConverter<DocAddress>
{
    static readonly string[] Fields = ["name", "address", "address2", "postCode", "city", "county", "country", "contact", "phone"];

    public override DocAddress? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String)
        {
            var lines = (reader.GetString() ?? "").Split('\n').Select(s => s.Trim()).Where(s => s != "").ToList();
            return new DocAddress(lines.ElementAtOrDefault(0) ?? "", lines.ElementAtOrDefault(1) ?? "", string.Join(L.T(", "), lines.Skip(2))).Clean();
        }
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException(L.T("Address must be an object or text"));
        var v = new string[Fields.Length];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString() ?? "";
            reader.Read();
            var i = Array.FindIndex(Fields, f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && reader.TokenType == JsonTokenType.String) v[i] = reader.GetString() ?? "";
            else reader.Skip();
        }
        return new DocAddress(v[0] ?? "", v[1] ?? "", v[2] ?? "", v[3] ?? "", v[4] ?? "", v[5] ?? "", v[6] ?? "", v[7] ?? "", v[8] ?? "");
    }

    public override void Write(Utf8JsonWriter writer, DocAddress value, JsonSerializerOptions options)
    {
        string[] v = [value.Name, value.Address, value.Address2, value.PostCode, value.City, value.County, value.Country, value.Contact, value.Phone];
        writer.WriteStartObject();
        for (var i = 0; i < Fields.Length; i++)
            if (!string.IsNullOrEmpty(v[i])) writer.WriteString(options.PropertyNamingPolicy == null ? char.ToUpperInvariant(Fields[i][0]) + Fields[i][1..] : Fields[i], v[i]);
        writer.WriteEndObject();
    }
}
