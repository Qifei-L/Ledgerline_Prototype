using System.Diagnostics;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Bulk;

/// count: items to add; movers: share of 库存 items that get a purchase and sales; from/to: posting dates (default: the allowed period up to today).
public record BulkItemsReq(int Count = 10000, int Seed = 7, decimal Movers = 0.15m, DateTime? From = null, DateTime? To = null);

/// Adds many varied items to the current book (the demo items stay as they are), plus movements for a subset.
/// Everything goes through the normal operations: AddCategory, AddItem, SetItem, Post.
public static class BulkItems
{
    /// A leaf category and how its items look.
    record Leaf(string[] Path, ItemType Type, string Unit, CostingMethod Costing, string GenProd, string Inv, string Vat,
        decimal Min, decimal Max, string Track, int Weight, string[] Stems, string[][] Specs);

    static readonly string[] Brands = ["宝钢", "鞍钢", "首钢", "沙钢", "河钢"];

    static Leaf Inv(string path, string unit, string costing, string genProd, string inv, decimal min, decimal max, int weight, string[] stems, string[][] specs, string track = "none") =>
        new(path.Split('/'), ItemType.Inventory, unit, CodeEnum.Parse<CostingMethod>(costing), genProd, inv, "VAT13", min, max, track, weight, stems, specs);

    static Leaf NonInv(string path, string unit, string genProd, decimal min, decimal max, int weight, string[] stems, string[][] specs) =>
        new(path.Split('/'), ItemType.NonInventory, unit, CostingMethod.Average, genProd, "", "VAT13", min, max, "none", weight, stems, specs);

    static Leaf Svc(string path, string unit, string vat, decimal min, decimal max, int weight, string[] stems, string[][] specs) =>
        new(path.Split('/'), ItemType.Service, unit, CostingMethod.Average, "服务", "", vat, min, max, "none", weight, stems, specs);

    static string[] R(string fmt, params int[] xs) => xs.Select(x => string.Format(fmt, x)).ToArray();

    static readonly string[] Regions = ["上海", "苏州", "杭州", "南京", "无锡", "宁波"];

    static readonly Leaf[] Leaves =
    [
        // 原材料 › 黑色金属
        Inv("原材料/黑色金属/板材/热轧板", "吨", "average", "钢材", "原材料", 3800, 5200, 6, ["热轧钢板", "热轧卷板", "花纹钢板"],
            [["Q235B", "Q345B", "SPHC", "SS400"], R("{0}mm", 2, 3, 4, 5, 6, 8, 10, 12, 16, 20), R("宽{0}", 1250, 1500, 1800, 2000), Brands]),
        Inv("原材料/黑色金属/板材/冷轧板", "吨", "average", "钢材", "原材料", 4500, 6200, 4, ["冷轧钢板", "冷轧卷"],
            [["SPCC", "DC01", "DC03", "DC04"], ["0.5mm", "0.6mm", "0.8mm", "1.0mm", "1.2mm", "1.5mm", "2.0mm"], R("宽{0}", 1000, 1250, 1500), Brands]),
        Inv("原材料/黑色金属/板材/镀锌板", "吨", "average", "钢材", "原材料", 5000, 6800, 3, ["镀锌钢板", "热镀锌卷"],
            [["DX51D", "DX52D", "S250GD"], ["0.4mm", "0.5mm", "0.8mm", "1.0mm", "1.5mm"], ["Z80", "Z120", "Z180", "Z275"], Brands]),
        Inv("原材料/黑色金属/型材/角钢", "吨", "average", "钢材", "原材料", 3900, 4800, 3, ["等边角钢", "不等边角钢"],
            [["Q235B", "Q355B"], ["25×3", "30×4", "40×4", "50×5", "63×6", "75×8", "90×8", "100×10"], R("{0}米", 6, 9, 12), Brands]),
        Inv("原材料/黑色金属/型材/槽钢", "吨", "average", "钢材", "原材料", 3900, 4900, 2, ["热轧槽钢"],
            [["Q235B", "Q355B"], R("{0}#", 5, 6, 8, 10, 12, 14, 16, 18, 20, 22, 25), R("{0}米", 6, 9, 12), Brands]),
        Inv("原材料/黑色金属/型材/工字钢", "吨", "average", "钢材", "原材料", 4000, 5000, 2, ["热轧工字钢"],
            [["Q235B", "Q355B"], R("{0}#", 10, 12, 14, 16, 18, 20, 22, 25, 28, 32, 36), R("{0}米", 6, 9, 12), Brands]),
        Inv("原材料/黑色金属/管材/无缝管", "吨", "average", "钢材", "原材料", 5200, 7500, 3, ["无缝钢管", "精密无缝管"],
            [["20#", "45#", "Q345B", "16Mn"], ["Φ25×3", "Φ32×3.5", "Φ48×4", "Φ60×5", "Φ89×6", "Φ108×6", "Φ159×8", "Φ219×8"], Brands]),
        Inv("原材料/黑色金属/管材/焊管", "吨", "average", "钢材", "原材料", 4200, 5600, 2, ["直缝焊管", "镀锌焊管"],
            [["Q195", "Q235B"], R("DN{0}", 15, 20, 25, 32, 40, 50, 65, 80, 100, 125, 150), ["2.0mm", "2.75mm", "3.25mm", "4.0mm"]]),
        // 原材料 › 有色金属
        Inv("原材料/有色金属/铜材/铜板", "吨", "fifo", "有色金属", "原材料", 62000, 78000, 2, ["紫铜板", "黄铜板"],
            [["T2", "TU1", "H62", "H65"], R("{0}mm", 1, 2, 3, 4, 5, 6, 8, 10), ["600×1500", "1000×2000"], ["江铜", "铜陵有色", "海亮"]], "lot"),
        Inv("原材料/有色金属/铜材/铜管", "吨", "fifo", "有色金属", "原材料", 64000, 82000, 2, ["紫铜管", "空调铜管"],
            [["TP2", "T2"], ["Φ6×0.8", "Φ9.52×0.8", "Φ12.7×1", "Φ15.88×1", "Φ19×1", "Φ22×1.2", "Φ28×1.2", "Φ35×1.5"], ["直管", "盘管"], ["海亮", "金龙", "金田", "耐乐"], ["15m", "30m", "50m"]], "lot"),
        Inv("原材料/有色金属/铝材/铝板", "吨", "fifo", "有色金属", "原材料", 18000, 26000, 2, ["铝板", "花纹铝板"],
            [["1060", "3003", "5052", "6061"], ["H24", "O", "T6"], R("{0}mm", 1, 2, 3, 4, 5, 6, 8, 10), ["南山", "明泰", "忠旺"]]),
        Inv("原材料/有色金属/铝材/铝型材", "吨", "fifo", "有色金属", "原材料", 20000, 28000, 2, ["工业铝型材", "门窗铝型材"],
            [["6063-T5", "6061-T6"], ["2020", "3030", "4040", "4545", "6060", "8080"], ["银白氧化", "黑色氧化", "喷砂"], ["1.2mm", "1.5mm", "2.0mm"], ["6米", "3米", "定尺"]]),
        // 原材料 › 化工
        Inv("原材料/化工/塑料粒子", "吨", "fifo", "化工", "原材料", 8000, 18000, 3, ["PP粒子", "PE粒子", "ABS粒子", "PC粒子", "PA66粒子"],
            [["注塑级", "挤出级", "吹膜级", "阻燃级"], ["本色", "黑色", "白色"], ["中石化", "巴斯夫", "LG化学", "万华"]], "lot"),
        Inv("原材料/化工/涂料", "箱", "fifo", "化工", "原材料", 300, 1800, 3, ["环氧底漆", "聚氨酯面漆", "醇酸防锈漆", "丙烯酸面漆"],
            [["灰", "白", "铁红", "黑", "天蓝", "中黄"], ["哑光", "半光", "高光"], ["20kg×1", "5kg×4", "1kg×12"], ["立邦", "海虹老人", "佐敦", "PPG", "嘉宝莉"]], "lot-expiry"),
        Inv("原材料/化工/溶剂", "箱", "fifo", "化工", "原材料", 120, 900, 2, ["稀释剂", "无水乙醇", "丙酮", "异丙醇", "乙酸乙酯", "二甲苯", "正己烷"],
            [["工业级", "分析纯", "化学纯", "电子级"], ["500ml×24", "2.5L×4", "20L×1"], ["国药", "西陇", "阿拉丁", "麦克林"]], "lot-expiry"),
        Inv("原材料/化工/胶粘剂", "箱", "fifo", "化工", "原材料", 200, 1500, 2, ["结构胶", "密封胶", "厌氧胶", "瞬干胶"],
            [["AB双组份", "单组份"], ["50ml×20", "300ml×24", "1kg×6"], ["乐泰", "汉高", "回天", "3M"]], "lot-expiry"),
        // 成品 › 机械零件
        Inv("成品/机械零件/轴承/深沟球轴承", "件", "average", "成品", "库存商品", 8, 380, 8, ["深沟球轴承"],
            [R("{0}", 6000, 6001, 6002, 6003, 6004, 6005, 6006, 6200, 6201, 6202, 6203, 6204, 6205, 6206, 6300, 6301, 6302, 6304, 6306, 6310), ["-2RS", "-ZZ", "开式"], ["P0", "P6", "P5"], ["人本", "哈轴", "瓦轴", "NSK"]]),
        Inv("成品/机械零件/轴承/圆锥滚子轴承", "件", "average", "成品", "库存商品", 25, 900, 5, ["圆锥滚子轴承"],
            [R("{0}", 30202, 30203, 30204, 30205, 30206, 30207, 30208, 30209, 30210, 30212, 30215, 30305, 30306, 30308, 30310, 32004, 32005, 32006, 32007, 32008, 32010, 32210, 32212, 32216, 32220),
             ["P0", "P6"], ["C0", "C3"], ["人本", "哈轴", "瓦轴", "洛轴", "TIMKEN", "SKF", "FAG"]]),
        Inv("成品/机械零件/轴承/调心球轴承", "件", "average", "成品", "库存商品", 30, 700, 3, ["调心球轴承"],
            [R("{0}", 1200, 1204, 1205, 1206, 1207, 1208, 1209, 1210, 1212, 1305, 1306, 1308, 2204, 2205, 2206, 2207, 2208, 2209, 2210, 2212, 2216, 2220), ["", "K"], ["C0", "C3"], ["人本", "哈轴", "瓦轴", "SKF", "NSK", "FAG"]]),
        Inv("成品/机械零件/齿轮/直齿轮", "件", "standard", "成品", "库存商品", 40, 1200, 4, ["直齿圆柱齿轮"],
            [["m1", "m1.5", "m2", "m2.5", "m3", "m4"], R("z{0}", 20, 24, 30, 36, 40, 48, 60, 72, 80), ["45#钢", "40Cr", "20CrMnTi"], ["6级", "7级", "8级"], ["调质", "渗碳淬火", "高频淬火"]]),
        Inv("成品/机械零件/齿轮/斜齿轮", "件", "standard", "成品", "库存商品", 60, 1800, 3, ["斜齿圆柱齿轮"],
            [["m1.5", "m2", "m2.5", "m3", "m4"], R("z{0}", 20, 25, 30, 40, 50, 60), ["15°", "20°"], ["40Cr", "20CrMnTi"], ["6级", "7级"], ["渗碳淬火", "高频淬火"]]),
        Inv("成品/机械零件/紧固件/螺栓", "箱", "average", "成品", "库存商品", 60, 600, 5, ["外六角螺栓", "内六角螺栓", "法兰螺栓"],
            [["M6", "M8", "M10", "M12", "M14", "M16", "M20", "M24"], R("×{0}", 20, 25, 30, 40, 50, 60, 80, 100), ["4.8级", "8.8级", "10.9级", "A2-70"]]),
        Inv("成品/机械零件/紧固件/螺母", "箱", "average", "成品", "库存商品", 40, 400, 3, ["六角螺母", "法兰螺母", "防松螺母"],
            [["M6", "M8", "M10", "M12", "M16", "M20", "M24"], ["4级", "8级", "10级", "A2-70"], ["镀锌", "发黑", "本色"], ["晋亿", "东明", "上标"]]),
        // 成品 › 整机
        Inv("成品/整机/泵", "件", "average", "成品", "库存商品", 2800, 36000, 3, ["ISG管道离心泵", "IS单级离心泵", "CDL多级泵"],
            [["32-125", "40-160", "50-160", "65-200", "80-250", "100-200"], ["1.5kW", "3kW", "5.5kW", "11kW", "15kW"], ["铸铁", "不锈钢304"], ["南方", "格兰富", "新界", "凯泉"]], "serial-some"),
        Inv("成品/整机/阀门", "件", "average", "成品", "库存商品", 120, 6800, 4, ["闸阀", "球阀", "截止阀", "蝶阀", "止回阀"],
            [["Z41H-16C", "Q41F-16P", "J41H-25", "D71X-16", "H44H-16"], R("DN{0}", 25, 32, 40, 50, 65, 80, 100, 150, 200), ["铸钢", "不锈钢", "球墨铸铁"]]),
        Inv("成品/整机/电机", "件", "average", "成品", "库存商品", 900, 28000, 3, ["YE3三相异步电机", "YE4超高效电机"],
            [["0.75kW", "1.5kW", "2.2kW", "4kW", "7.5kW", "11kW", "18.5kW", "30kW", "55kW"], ["2极", "4极", "6极"], ["B3", "B5", "B35"], ["西门子", "ABB", "卧龙", "皖南"]], "serial-some"),
        // 电子
        Inv("电子/元器件/电阻", "箱", "average", "电子", "库存商品", 20, 160, 4, ["贴片电阻"],
            [["0402", "0603", "0805", "1206"], ["1Ω", "10Ω", "22Ω", "100Ω", "220Ω", "330Ω", "1kΩ", "2.2kΩ", "4.7kΩ", "10kΩ", "22kΩ", "47kΩ", "100kΩ", "1MΩ"], ["1%", "5%"], ["国巨", "风华", "厚声"], ["5000只/盘", "10000只/盘"]]),
        Inv("电子/元器件/电容", "箱", "average", "电子", "库存商品", 30, 400, 4, ["贴片电容", "铝电解电容", "钽电容"],
            [["10pF", "100nF", "1μF", "10μF", "47μF", "100μF", "470μF"], ["16V", "25V", "50V", "100V"], ["村田", "三星", "风华", "尼吉康"]]),
        Inv("电子/元器件/芯片", "件", "fifo", "电子", "库存商品", 2, 260, 4, ["STM32F103C8T6", "STM32F407VGT6", "ESP32-WROOM-32", "GD32F303", "TPS54331", "LM2596S", "AMS1117-3.3", "CH340G", "MAX232", "NE555"],
            [["原装", "工业级", "车规级"], ["LQFP48", "LQFP100", "QFN32", "SOP8", "SOP16", "TSSOP20"], ["卷带", "托盘", "散装"]], "lot"),
        Inv("电子/模块/电源模块", "件", "average", "电子", "库存商品", 45, 1600, 3, ["开关电源", "导轨电源", "DC-DC模块"],
            [["S-50", "S-100", "S-200", "S-350", "NDR-120", "HDR-60"], ["-5V", "-12V", "-24V", "-48V"], ["明纬", "台达", "金升阳"]]),
        Inv("电子/模块/传感器", "件", "average", "电子", "库存商品", 35, 3800, 3, ["电感式接近开关", "光电传感器", "压力变送器", "温度变送器"],
            [["M8", "M12", "M18", "M30"], ["NPN常开", "PNP常开", "4-20mA"], ["欧姆龙", "倍加福", "西克", "国产"], ["2m线", "5m线", "插头式"]]),
        Inv("电子/仪器仪表/检测仪器", "件", "specific", "电子", "库存商品", 600, 68000, 2, ["数字示波器", "数字万用表", "红外测温仪", "超声波测厚仪", "涂层测厚仪"],
            [["入门型", "标准型", "高精度型"], ["Fluke", "Tektronix", "优利德", "泰克"], ["Pro", "Plus", "X1", "X2", "S"], ["基础配置", "扩展配置"]], "serial"),
        // 办公用品 (non-inventory)
        NonInv("办公用品/纸品", "箱", "办公", 80, 300, 2, ["复印纸", "打印纸", "便签纸"],
            [["A4", "A3", "B5"], ["70g", "80g"], ["得力", "晨光", "亚太森博", "APP金光", "UPM", "Double A"], ["5包/箱", "8包/箱", "10包/箱"], ["A级", "AA级"]]),
        NonInv("办公用品/文具", "箱", "办公", 20, 260, 2, ["中性笔", "文件夹", "订书机", "长尾夹", "笔记本"],
            [["黑色", "蓝色", "红色", "混色"], ["得力", "晨光", "齐心", "国誉"], ["10个/盒", "12个/盒", "24个/盒", "单个"]]),
        NonInv("办公用品/耗材", "件", "办公", 60, 1200, 2, ["硒鼓", "墨盒", "碳粉"],
            [["HP", "Canon", "Brother", "联想"], ["CF226A", "CRG-337", "TN-2325", "LT2451", "803XL"], ["黑色", "青色", "品红", "黄色"], ["标准容量", "大容量"], ["原装", "兼容"]]),
        // 包装材料
        Inv("包装材料/纸箱", "件", "average", "包材", "原材料", 1, 18, 2, ["三层瓦楞纸箱", "五层瓦楞纸箱", "七层瓦楞纸箱"],
            [["200×150×150", "300×200×200", "350×250×250", "400×300×300", "450×350×300", "500×400×400", "600×400×400", "700×500×500", "800×600×500"],
             ["A楞", "B楞", "E楞", "AB楞", "BC楞"], ["普通", "加硬", "防潮"], ["无印刷", "单色印刷", "彩印"]]),
        NonInv("包装材料/托盘", "件", "辅料", 45, 380, 1, ["木托盘", "塑料托盘", "免熏蒸托盘"],
            [["1200×1000", "1200×800", "1100×1100"], ["双面", "单面", "九脚"], ["动载1T", "动载1.5T", "动载2T"], ["蓝", "黑", "灰"]]),
        NonInv("包装材料/缠绕膜", "箱", "辅料", 60, 260, 1, ["PE缠绕膜", "手用拉伸膜"],
            [["50cm", "45cm"], ["15μm", "20μm", "23μm"], ["透明", "黑色"], ["2kg", "3kg", "5kg"], ["永新", "大唐", "双星"]]),
        // 服务
        Svc("服务/安装", "小时", "VAT6", 120, 600, 1, ["设备安装", "管道安装", "电气安装", "钢结构安装"], [["标准", "高空作业", "夜间加急"], ["初级技师", "高级技师"], Regions]),
        Svc("服务/维修", "小时", "VAT6", 100, 500, 1, ["设备维修", "泵阀维修", "电机维修", "仪表校准"], [["上门", "返厂"], ["标准", "加急"], Regions]),
        Svc("服务/咨询", "小时", "VAT6", 300, 2500, 1, ["技术咨询", "工艺咨询", "质量体系咨询", "节能诊断"], [["初级顾问", "高级顾问", "专家"], Regions]),
        Svc("服务/培训", "小时", "VAT6", 200, 1500, 1, ["操作培训", "安全培训", "维护保养培训", "PLC编程培训", "焊接技能培训"], [["现场", "线上"], ["基础班", "进阶班", "认证班"], Regions]),
        Svc("服务/运输", "次", "VAT9", 200, 3000, 1, ["公路运输", "同城配送", "冷链运输"], [["华东", "华南", "华北", "西南"], ["整车", "零担"], Regions]),
    ];

    /// Posting setup rows the generated items need (created only where missing).
    static void Setup(BcMaster m)
    {
        foreach (var (code, desc) in new[] { ("有色金属", "铜、铝等有色金属"), ("化工", "塑料粒子、涂料、溶剂等化工原料"), ("电子", "电子元器件、模块、仪器"),
                     ("包材", "纸箱等包装材料"), ("办公", "办公用品（不入库）"), ("辅料", "包装等辅助材料（不入库）") })
            if (m.GenProdGroups.All(g => g.Code != code)) GlOps.PutGroup(m, new("gen-prod", code, desc));
        foreach (var (code, desc) in new[] { ("原材料", "生产用原材料"), ("库存商品", "可直接销售的商品") })
            if (m.InvGroups.All(g => g.Code != code)) GlOps.PutGroup(m, new("inventory", code, desc));
        foreach (var gp in new[] { "有色金属", "化工", "电子", "包材" })
            foreach (var bus in new[] { "国内", "出口", "" })
                if (!m.GeneralSetups.Any(g => g.GenBus == bus && g.GenProd == gp))
                    GlOps.PutGeneralSetup(m, new(bus, gp, bus == "" ? null : bus == "出口" ? "600102" : "600101", "640101", "1401", "1901"));
        // Some generated items carry an 间接成本 %: their purchases need 已分摊间接费用.
        if (m.Accounts.All(a => a.Code != "640190")) GlOps.AddAccount(m, new("640190", "已分摊间接费用"));
        foreach (var gp in new[] { "钢材", "贵金属", "成品", "有色金属", "化工", "电子", "包材" })
            foreach (var bus in new[] { "国内", "出口", "进口", "" })
                if (m.GeneralSetups.FirstOrDefault(g => g.GenBus == bus && g.GenProd == gp) is { OverheadAppliedAccountId: 0 })
                    GlOps.PutGeneralSetup(m, new(bus, gp, OverheadApplied: "640190"));
        foreach (var (gp, purchase) in new[] { ("办公", "6602"), ("辅料", "6601") })
            foreach (var bus in new[] { "国内", "出口", "" })
                if (!m.GeneralSetups.Any(g => g.GenBus == bus && g.GenProd == gp))
                    GlOps.PutGeneralSetup(m, new(bus, gp, "600101", null, purchase, null));
        if (m.Taxes.All(t => t.Code != "VAT9"))
            GlOps.PutTax(m, new("VAT9", "国内交通运输 9%", 9, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S9"], PurchaseTags: ["P9"]));
        foreach (var leaf in Leaves)
            for (var i = 0; i < leaf.Path.Length; i++)
                if (m.Categories.All(c => c.Code != leaf.Path[i]))
                    GlOps.AddCategory(m, new(leaf.Path[i], i == 0 ? null : leaf.Path[i - 1], string.Join(" › ", leaf.Path.Take(i + 1))));
    }

    record Plan(Item Item, Leaf Leaf, decimal Cost);

    public static object Run(GlBook gl, BulkItemsReq r)
    {
        if (r.Count < 1 || r.Count > 50000) throw new ArgumentException("count 要在 1 ~ 50000 之间");
        var m = gl.M;
        var rnd = new Random(r.Seed);
        var sw = Stopwatch.StartNew();
        var itemsBefore = m.Items.Count;
        var catsBefore = m.Categories.Count;
        m.Quiet = true;
        try
        {
            // 1. Categories, setup rows and items
            Setup(m);
            var total = Leaves.Sum(l => l.Weight);
            var plans = new List<Plan>();
            for (var k = 0; k < r.Count; k++)
            {
                var pick = rnd.Next(total);
                var leaf = Leaves.First(l => (pick -= l.Weight) < 0);
                var name = Name(m, leaf, rnd);
                var price = Math.Round(leaf.Min + (leaf.Max - leaf.Min) * (decimal)rnd.NextDouble(), leaf.Max < 50 ? 2 : 0, MidpointRounding.AwayFromZero);
                var cost = Math.Round(price * (0.6m + 0.25m * (decimal)rnd.NextDouble()), 2, MidpointRounding.AwayFromZero);
                // "serial-some": 四成序列号、其余不追踪（造数规则，不是追踪代码）。
                var track = leaf.Track == "serial-some" ? (rnd.NextDouble() < 0.4 ? TrackingCode.Serial : TrackingCode.None) : CodeEnum.Parse<TrackingCode>(leaf.Track);
                var calc = rnd.NextDouble() switch { < 0.7 => PriceProfitCalc.None, < 0.9 => PriceProfitCalc.PriceFromProfit, _ => PriceProfitCalc.ProfitFromPrice };
                var item = GlOps.AddItem(m, new(name, leaf.Unit, Category: leaf.Path[^1], CostingMethod: leaf.Costing,
                    GenProdPostingGroup: leaf.GenProd, InventoryPostingGroup: leaf.Inv == "" ? null : leaf.Inv, Taxes: [leaf.Vat],
                    Type: leaf.Type,
                    UnitPrice: price, ProfitPercent: calc == PriceProfitCalc.PriceFromProfit ? rnd.Next(10, 36) : 0, PriceProfitCalc: calc,
                    StandardCost: leaf.Costing == CostingMethod.Standard ? cost : null,
                    IndirectCostPercent: leaf.Type == ItemType.Inventory && rnd.NextDouble() < 0.3 ? rnd.Next(1, 6) : null,
                    TrackingCode: leaf.Type == ItemType.Inventory ? track : null));
                plans.Add(new(item, leaf, cost));
            }
            var masterMs = sw.ElapsedMilliseconds;

            // 2. Movements for a subset, posted in date order
            sw.Restart();
            var from = r.From ?? gl.AllowFrom;
            var today = gl.Today();
            var to = r.To ?? (today < gl.AllowTo && today >= gl.AllowFrom ? today : gl.AllowTo);
            if (to < from) throw new ArgumentException("to 早于 from");
            var docs = Movements(plans, rnd, from, to, r.Movers);
            var failed = new List<string>();
            var nFailed = 0;
            foreach (var d in docs.OrderBy(x => x.Date).ThenBy(x => x.Type == "purchase" ? 0 : 1).ThenBy(x => x.Seq))
            {
                try { GlOps.Post(gl, d.Req); }
                catch (Exception e) when (e is ArgumentException or DomainException) { nFailed++; if (failed.Count < 5) failed.Add(e.Message); }
            }
            var postMs = sw.ElapsedMilliseconds;

            // 3. A few blocked items (after their movements, as in real life)
            foreach (var p in plans)
            {
                var x = rnd.NextDouble();
                if (x < 0.02) p.Item.Blocked = true;
                else if (x < 0.05) p.Item.SalesBlocked = true;
                else if (x < 0.06) p.Item.PurchaseBlocked = true;
            }
            m.Quiet = false;
            m.Log("商品", $"批量生成 {r.Count} 个", "批量生成", null, $"种子 {r.Seed}，{docs.Count} 张单据", "新增");
            return new
            {
                itemsAdded = m.Items.Count - itemsBefore, categoriesAdded = m.Categories.Count - catsBefore, categories = m.Categories.Count,
                byType = plans.GroupBy(p => p.Item.Type.Text()).ToDictionary(g => g.Key, g => g.Count()),
                tracked = plans.Count(p => p.Item.Tracking != TrackingCode.None),
                blocked = plans.Count(p => p.Item.Blocked || p.Item.SalesBlocked || p.Item.PurchaseBlocked),
                documents = docs.Count, failed = nFailed, failedExamples = failed,
                from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"),
                masterMs, postMs, perDocMs = Math.Round((double)postMs / Math.Max(1, docs.Count), 3)
            };
        }
        finally { m.Quiet = false; }
    }

    static string Name(BcMaster m, Leaf leaf, Random rnd)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var parts = new List<string> { leaf.Stems[rnd.Next(leaf.Stems.Length)] };
            foreach (var s in leaf.Specs) { var v = s[rnd.Next(s.Length)]; if (v != "") parts.Add(v); }
            var name = string.Join(" ", parts);
            if (m.ItemByName(name) == null) return name;
        }
        // All combinations taken: a numbered variant.
        var b = $"{leaf.Stems[rnd.Next(leaf.Stems.Length)]} {string.Join(" ", leaf.Specs.Select(s => s[rnd.Next(s.Length)]))}";
        for (var n = 2; ; n++) if (m.ItemByName($"{b} 款{n}") == null) return $"{b} 款{n}";
    }

    record GenDoc(DateTime Date, string Type, int Seq, DocReq Req);

    static List<GenDoc> Movements(List<Plan> plans, Random rnd, DateTime from, DateTime to, decimal movers)
    {
        var docs = new List<GenDoc>();
        var days = Math.Max(0, (to - from).Days);
        DateTime Day(int lo, int hi) => from.AddDays(rnd.Next(lo, Math.Max(lo, hi) + 1));
        decimal Vary(decimal p) => Math.Round(p * (0.92m + 0.16m * (decimal)rnd.NextDouble()), 2, MidpointRounding.AwayFromZero);
        string Customer() => rnd.NextDouble() < 0.85 ? "华东机械" : "Pacific Trading";
        void Add(DateTime d, string type, string? contact, List<LineReq> lines) =>
            docs.Add(new(d, type, docs.Count, new DocReq(type, d, contact, "主仓库", null, lines)));

        foreach (var p in plans)
        {
            var i = p.Item;
            var x = rnd.NextDouble();
            switch (i.Type)
            {
                case ItemType.Service:
                    if (x < 0.25) for (var k = rnd.Next(1, 4); k > 0; k--)
                        Add(Day(0, days), "sale", Customer(), [new(i.Name, rnd.Next(1, 17), Vary(i.UnitPrice), null, null, 0, 0, null)]);
                    break;
                case ItemType.NonInventory:
                    if (x < 0.25) Add(Day(0, days), "purchase", "上海钢材供应", [new(i.Name, rnd.Next(1, 40), Vary(p.Cost), null, null, 0, 0, null)]);
                    break;
                default:
                    if (x >= (double)movers) break;
                    var bought = i.Unit switch { "吨" => rnd.Next(5, 61), "箱" => rnd.Next(20, 301), _ => rnd.Next(10, 201) };
                    if (i.Tracking == TrackingCode.Serial) bought = rnd.Next(1, 5);
                    var pd = Day(0, days / 2);
                    var line = i.Tracking switch
                    {
                        TrackingCode.Serial => new LineReq(i.Name, bought, Vary(p.Cost), null, null, 0, 0, null,
                            Tracking: Enumerable.Range(1, bought).Select(n => new TrackReq(Serial: $"{i.No}-SN{n:00}")).ToList()),
                        TrackingCode.Lot or TrackingCode.LotExpiry => new LineReq(i.Name, bought, Vary(p.Cost), null, null, 0, 0, null,
                            Lot: $"L{i.No}-{pd:yyMMdd}", Expiry: i.Tracking == TrackingCode.LotExpiry ? pd.AddYears(rnd.Next(1, 4)) : null),
                        _ => new LineReq(i.Name, bought, Vary(p.Cost), null, null, 0, 0, null)
                    };
                    Add(pd, "purchase", "上海钢材供应", [line]);
                    var offset = (pd - from).Days;
                    for (var k = rnd.Next(1, 3); k > 0; k--)
                    {
                        var sd = Day(offset, days);
                        if (i.Tracking == TrackingCode.Serial)
                        {
                            if (k > bought) continue;
                            Add(sd, "sale", Customer(), [new(i.Name, 1, Vary(i.UnitPrice), null, null, 0, 0, null, Serial: $"{i.No}-SN{k:00}")]);
                        }
                        else
                        {
                            var q = Math.Max(1, (int)(bought * (0.1 + 0.25 * rnd.NextDouble())));
                            Add(sd, "sale", Customer(), [new(i.Name, q, Vary(i.UnitPrice), null, null, 0, 0, null)]);
                        }
                    }
                    break;
            }
        }
        return docs;
    }
}
