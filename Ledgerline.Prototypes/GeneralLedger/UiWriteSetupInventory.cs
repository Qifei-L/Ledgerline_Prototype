namespace Ledgerline.Prototypes.GeneralLedger;

// 设置 › 存货: the editable lists item-charge-setup (key { id = no. }) and setup-locations (key { id = code }).
public static partial class UiData
{
    public static void RegisterSetupInventoryWrites() => RegisterTables(new ChargeTable(), new LocationTable());

    // =====================================================================================================
    // 地点 (Locations): create, rename while unused, delete while unused
    // =====================================================================================================

    sealed class LocationTable : SetupTable
    {
        public override string Name => "setup-locations";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Order => ["useAsInTransit"];

        /// Everything that points at the location (by id, or by name for the inventory posting setup and the cards).
        static int Usage(GlBook gl, Location l) =>
            gl.Iles.Count(e => e.LocationId == l.Id) + gl.Docs.Count(d => d.LocationId == l.Id || d.ToLocationId == l.Id)
            + gl.PurchDrafts.Count(d => d.LocationId == l.Id) + gl.SalesDrafts.Count(d => d.LocationId == l.Id)
            + gl.TransferOrders.Count(t => t.FromId == l.Id || t.ToId == l.Id || t.InTransitId == l.Id)
            + gl.Whse.Bins.Count(b => b.LocationId == l.Id) + gl.Plan.Skus.Count(s => s.LocationId == l.Id)
            + gl.M.InventorySetups.Count(s => s.Location == l.Name)
            + gl.M.Contacts.Count(c => c.Cust.LocationCode == l.Name || c.Vend.LocationCode == l.Name);

        static Location Find(GlBook gl, string id) => gl.M.Locations.FirstOrDefault(l => l.Name == id) ?? throw new ArgumentException($"没有地点：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.Locations.Select(l => R(("id", l.Name), ("code", l.Name),
            ("useAsInTransit", YN(l.UseAsInTransit)), ("binMandatory", YN(l.BinMandatory)), ("defaultBinCode", l.DefaultBin),
            ("inventorySetups", gl.M.InventorySetups.Count(s => s.Location == l.Name)), ("entries", gl.Iles.Count(e => e.LocationId == l.Id)), ("used", Usage(gl, l))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").Trim();
            CheckCode(code, "地点");
            if (gl.M.Locations.Any(l => l.Name.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有地点 {code}");
            return GlOps.AddLocation(gl.M, new LocationReq(code)).Name;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var l = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.Trim();
                    if (code == l.Name) return id;
                    CheckCode(code, "地点");
                    if (gl.M.Locations.Any(x => x != l && x.Name.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有地点 {code}");
                    if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"地点 {l.Name} 已有 {n} 处在用（分录、单据、库位、存货过账设置…），原型不改它的代码");
                    gl.M.Log("仓库", l.Name, "名称", l.Name, code);
                    l.Name = code;
                    return code;
                }
                case "useAsInTransit":
                {
                    var b = YesNo(value);
                    if (b == l.UseAsInTransit) return id;
                    if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"地点 {l.Name} 已有 {n} 处在用，不能改「用作在途」（BC：有分录或单据时不能改）");
                    if (b && l.BinMandatory) throw new ArgumentException("库位强制的地点不能用作在途");
                    gl.M.Log("仓库", l.Name, "用作在途", YN(l.UseAsInTransit), YN(b));
                    l.UseAsInTransit = b;
                    return id;
                }
                case "binMandatory" or "defaultBinCode": throw new ArgumentException("库位强制和默认库位在 存货 › 地点 上改");
                default: throw new ArgumentException($"地点上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var l = Find(gl, id);
            if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"不能删除地点 {l.Name}：已有 {n} 处在用（商品分类账分录、单据、调拨单、库位、存货过账设置、卡片）");
            gl.M.Locations.Remove(l);
            gl.M.Log("仓库", l.Name, "名称", l.Name, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.Locations.Remove(Find(gl, id));
    }

    // ---------- 商品附加费 (Item Charges) ----------

    sealed class ChargeTable : SetupTable
    {
        public override string Name => "item-charge-setup";
        public override string[] Keys => ["no"];
        public override string Deciding => "no";
        public override string[] Search => ["no", "description"];

        /// In use while value entries, posted document lines or open purchase lines carry it. BC deletes an item charge
        /// regardless; the prototype refuses, since the entries and lines refer to it by number.
        static int Usage(GlBook gl, string no) =>
            gl.Values.Count(v => v.ChargeNo == no) + gl.Docs.Sum(d => d.Lines.Count(l => l.ChargeNo == no))
            + gl.PurchDrafts.Sum(d => d.Lines.Count(l => l.Type == PurchLineType.ChargeItem && l.No.Equals(no, StringComparison.OrdinalIgnoreCase)));

        static ItemCharge Find(GlBook gl, string id) => gl.M.ItemCharges.FirstOrDefault(c => c.No == id) ?? throw new ArgumentException($"没有商品附加费：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param)
        {
            var assigned = gl.Values.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            return gl.M.ItemCharges.Select(c => R(("id", c.No), ("no", c.No), ("description", c.Description), ("genProd", c.GenProd), ("vatProd", c.VatProd),
                ("assigned", assigned.GetValueOrDefault(c.No))));
        }

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var no = (v.GetValueOrDefault("no") ?? "").ToUpperInvariant();
            if (no == "") throw new ArgumentException("编号不能为空");
            if (gl.M.ItemCharges.Any(c => c.No.Equals(no, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有商品附加费 {no}");
            return InventoryCostOps.PutCharge(gl.M, no, new ItemChargeReq()).No;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var c = Find(gl, id);
            switch (field)
            {
                case "no":
                {
                    var no = value.ToUpperInvariant();
                    if (no == c.No) return id;
                    if (no == "") throw new ArgumentException("编号不能为空");
                    if (m.ItemCharges.Any(x => x != c && x.No.Equals(no, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有商品附加费 {no}");
                    if (Usage(gl, c.No) is > 0 and var n) throw new ArgumentException($"商品附加费 {c.No} 已有 {n} 条分录或单据行，不能改编号");
                    m.Log("商品附加费", c.No, "编号", c.No, no);
                    c.No = no;
                    return no;
                }
                case "description": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(Description: value)); break;
                case "genProd": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(GenProdPostingGroup: ExistingGroup(m.GenProdGroups, value, "一般产品过账组"))); break;
                case "vatProd": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(VatProdPostingGroup: ExistingGroup(m.VatProdGroups, value, "增值税产品过账组"))); break;
                default: throw new ArgumentException($"商品附加费上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var c = Find(gl, id);
            gl.M.ItemCharges.Remove(c);
            gl.M.Log("商品附加费", c.No, "编号", c.No, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var c = Find(gl, id);
            return Usage(gl, c.No) is > 0 and var n ? $"商品附加费 {c.No} 已有 {n} 条价值分录或单据行用它。删除后，这些分录和行仍留着这个编号。仍要删除吗？" : null;
        }

        public override void Remove(GlBook gl, string id) => gl.M.ItemCharges.Remove(Find(gl, id));
    }
}
