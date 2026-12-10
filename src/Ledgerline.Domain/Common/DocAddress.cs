using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Domain.GeneralLedger;

/// The address on a document (ship-to address, invoice address / vendor address): a snapshot stored by detail columns. When an address is picked it is copied from the party card or the warehouse, and can be changed field by field on the document;
/// after that, changes to the address on the card do not change the one on the document. It has no effect on posting.
/// Earlier the address on a document was one piece of text: when old data is read (a string in the JSON) it is split into the fields by line (DocAddressJsonConverter).
[JsonConverter(typeof(DocAddressJsonConverter))]
public sealed record DocAddress(string Name = "", string Address = "", string Address2 = "", string PostCode = "", string City = "",
    string County = "", string Country = "", string Contact = "", string Phone = "")
{
    /// All fields empty = no address.
    public bool IsBlank => new[] { Name, Address, Address2, PostCode, City, County, Country, Contact, Phone }.All(string.IsNullOrWhiteSpace);

    /// Each field is trimmed of leading and trailing spaces; all empty = null.
    public DocAddress? Clean()
    {
        static string T(string? s) => s?.Trim() ?? "";
        var a = new DocAddress(T(Name), T(Address), T(Address2), T(PostCode), T(City), T(County), T(Country), T(Contact), T(Phone));
        return a.IsBlank ? null : a;
    }

    /// The address arranged in several lines (for display and printing): name; address 1; address 2; postal code city state country; contact phone. Empty lines are not output.
    public IReadOnlyList<string> Lines() => new[]
    {
        Name, Address, Address2,
        string.Join(" ", new[] { PostCode, City, County, Country }.Where(s => !string.IsNullOrWhiteSpace(s))),
        string.Join(" ", new[] { Contact, Phone }.Where(s => !string.IsNullOrWhiteSpace(s)))
    }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();

    /// One piece of text (multiple lines); also used in the change records.
    public override string ToString() => string.Join("\n", Lines());
}

/// JSON of DocAddress: written as an object; when reading, both an object and the old data of one piece of text (first line the name, second and third lines the address, the rest merged into address 2) are accepted.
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
