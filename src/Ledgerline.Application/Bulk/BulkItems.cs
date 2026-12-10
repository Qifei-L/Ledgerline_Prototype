using System.Diagnostics;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Bulk;

/// count: items to add; movers: share of inventory items that get a purchase and sales; from/to: posting dates (default: the allowed period up to today).
public record BulkItemsReq(int Count = 10000, int Seed = 7, decimal Movers = 0.15m, DateTime? From = null, DateTime? To = null);

/// Adds many varied items to the current book (the demo items stay as they are), plus movements for a subset.
/// Everything goes through the normal operations: AddCategory, AddItem, SetItem, Post.
public static class BulkItems
{
    /// A leaf category and how its items look.
    record Leaf(string[] Path, ItemType Type, string Unit, CostingMethod Costing, string GenProd, string Inv, string Vat,
        decimal Min, decimal Max, string Track, int Weight, string[] Stems, string[][] Specs);

    static string[] Brands => L.Cached<string[]>(() => [L.T("Baosteel"), L.T("Ansteel"), L.T("Shougang"), L.T("Shagang"), L.T("HBIS")]);

    static Leaf Inv(string path, string unit, string costing, string genProd, string inv, decimal min, decimal max, int weight, string[] stems, string[][] specs, string track = "none") =>
        new(path.Split('/'), ItemType.Inventory, unit, CodeEnum.Parse<CostingMethod>(costing), genProd, inv, "VAT13", min, max, track, weight, stems, specs);

    static Leaf NonInv(string path, string unit, string genProd, decimal min, decimal max, int weight, string[] stems, string[][] specs) =>
        new(path.Split('/'), ItemType.NonInventory, unit, CostingMethod.Average, genProd, "", "VAT13", min, max, "none", weight, stems, specs);

    static Leaf Svc(string path, string unit, string vat, decimal min, decimal max, int weight, string[] stems, string[][] specs) =>
        new(path.Split('/'), ItemType.Service, unit, CostingMethod.Average, L.T("Service"), "", vat, min, max, "none", weight, stems, specs);

    static string[] R(string fmt, params int[] xs) => xs.Select(x => string.Format(fmt, x)).ToArray();

    static string[] Regions => L.Cached<string[]>(() => [L.T("Shanghai"), L.T("Suzhou"), L.T("Hangzhou"), L.T("Nanjing"), L.T("Wuxi"), L.T("Ningbo")]);

    static Leaf[] Leaves => L.Cached<Leaf[]>(() => [
        // Raw materials > Ferrous metals
        Inv(L.T("Raw materials/Ferrous metals/Plate/Hot-rolled plate"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 3800, 5200, 6, [L.T("Hot-rolled steel plate"), L.T("Hot-rolled coil"), L.T("Checkered steel plate")],
            [["Q235B", "Q345B", "SPHC", "SS400"], R("{0}mm", 2, 3, 4, 5, 6, 8, 10, 12, 16, 20), R(L.T("Width {0}"), 1250, 1500, 1800, 2000), Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Plate/Cold-rolled plate"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 4500, 6200, 4, [L.T("Cold-rolled steel plate"), L.T("Cold-rolled coil")],
            [["SPCC", "DC01", "DC03", "DC04"], ["0.5mm", "0.6mm", "0.8mm", "1.0mm", "1.2mm", "1.5mm", "2.0mm"], R(L.T("Width {0}"), 1000, 1250, 1500), Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Plate/Galvanized plate"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 5000, 6800, 3, [L.T("Galvanized steel plate"), L.T("Hot-dip galvanized coil")],
            [["DX51D", "DX52D", "S250GD"], ["0.4mm", "0.5mm", "0.8mm", "1.0mm", "1.5mm"], ["Z80", "Z120", "Z180", "Z275"], Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Sections/Angle steel"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 3900, 4800, 3, [L.T("Equal angle steel"), L.T("Unequal angle steel")],
            [["Q235B", "Q355B"], ["25×3", "30×4", "40×4", "50×5", "63×6", "75×8", "90×8", "100×10"], R(L.T("{0} m"), 6, 9, 12), Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Sections/Channel steel"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 3900, 4900, 2, [L.T("Hot-rolled channel steel")],
            [["Q235B", "Q355B"], R("{0}#", 5, 6, 8, 10, 12, 14, 16, 18, 20, 22, 25), R(L.T("{0} m"), 6, 9, 12), Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Sections/I-beam"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 4000, 5000, 2, [L.T("Hot-rolled I-beam")],
            [["Q235B", "Q355B"], R("{0}#", 10, 12, 14, 16, 18, 20, 22, 25, 28, 32, 36), R(L.T("{0} m"), 6, 9, 12), Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Pipes/Seamless pipe"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 5200, 7500, 3, [L.T("Seamless steel pipe"), L.T("Precision seamless pipe")],
            [["20#", "45#", "Q345B", "16Mn"], ["Φ25×3", "Φ32×3.5", "Φ48×4", "Φ60×5", "Φ89×6", "Φ108×6", "Φ159×8", "Φ219×8"], Brands]),
        Inv(L.T("Raw materials/Ferrous metals/Pipes/Welded pipe"), L.T("Ton"), "average", L.T("Steel"), L.T("Raw materials"), 4200, 5600, 2, [L.T("Straight seam welded pipe"), L.T("Galvanized welded pipe")],
            [["Q195", "Q235B"], R("DN{0}", 15, 20, 25, 32, 40, 50, 65, 80, 100, 125, 150), ["2.0mm", "2.75mm", "3.25mm", "4.0mm"]]),
        // Raw materials > Non-ferrous metals
        Inv(L.T("Raw materials/Non-ferrous metals/Copper/Copper plate"), L.T("Ton"), "fifo", L.T("Non-ferrous metals"), L.T("Raw materials"), 62000, 78000, 2, [L.T("Red copper plate"), L.T("Brass plate")],
            [["T2", "TU1", "H62", "H65"], R("{0}mm", 1, 2, 3, 4, 5, 6, 8, 10), ["600×1500", "1000×2000"], [L.T("Jiangxi Copper"), L.T("Tongling Nonferrous"), L.T("Hailiang")]], "lot"),
        Inv(L.T("Raw materials/Non-ferrous metals/Copper/Copper pipe"), L.T("Ton"), "fifo", L.T("Non-ferrous metals"), L.T("Raw materials"), 64000, 82000, 2, [L.T("Red copper pipe"), L.T("Air-conditioning copper pipe")],
            [["TP2", "T2"], ["Φ6×0.8", "Φ9.52×0.8", "Φ12.7×1", "Φ15.88×1", "Φ19×1", "Φ22×1.2", "Φ28×1.2", "Φ35×1.5"], [L.T("Straight pipe"), L.T("Coil pipe")], [L.T("Hailiang"), L.T("Golden Dragon"), L.T("Jintian"), L.T("Nailer")], ["15m", "30m", "50m"]], "lot"),
        Inv(L.T("Raw materials/Non-ferrous metals/Aluminum/Aluminum plate"), L.T("Ton"), "fifo", L.T("Non-ferrous metals"), L.T("Raw materials"), 18000, 26000, 2, [L.T("Aluminum plate"), L.T("Checkered aluminum plate")],
            [["1060", "3003", "5052", "6061"], ["H24", "O", "T6"], R("{0}mm", 1, 2, 3, 4, 5, 6, 8, 10), [L.T("Nanshan"), L.T("Mingtai"), L.T("Zhongwang")]]),
        Inv(L.T("Raw materials/Non-ferrous metals/Aluminum/Aluminum profile"), L.T("Ton"), "fifo", L.T("Non-ferrous metals"), L.T("Raw materials"), 20000, 28000, 2, [L.T("Industrial aluminum profile"), L.T("Door and window aluminum profile")],
            [["6063-T5", "6061-T6"], ["2020", "3030", "4040", "4545", "6060", "8080"], [L.T("Silver anodized"), L.T("Black anodized"), L.T("Sandblasted")], ["1.2mm", "1.5mm", "2.0mm"], [L.T("6 m"), L.T("3 m"), L.T("Fixed length")]]),
        // Raw materials > Chemicals
        Inv(L.T("Raw materials/Chemicals/Plastic resin"), L.T("Ton"), "fifo", L.T("Chemicals"), L.T("Raw materials"), 8000, 18000, 3, [L.T("PP resin"), L.T("PE resin"), L.T("ABS resin"), L.T("PC resin"), L.T("PA66 resin")],
            [[L.T("Injection grade"), L.T("Extrusion grade"), L.T("Blown film grade"), L.T("Flame-retardant grade")], [L.T("Natural color"), L.T("Black color"), L.T("White color")], [L.T("Sinopec"), L.T("BASF"), L.T("LG Chem"), L.T("Wanhua")]], "lot"),
        Inv(L.T("Raw materials/Chemicals/Paint"), L.T("Box"), "fifo", L.T("Chemicals"), L.T("Raw materials"), 300, 1800, 3, [L.T("Epoxy primer"), L.T("Polyurethane topcoat"), L.T("Alkyd anti-rust paint"), L.T("Acrylic topcoat")],
            [[L.T("Grey"), L.T("White"), L.T("Iron red"), L.T("Black"), L.T("Sky blue"), L.T("Medium yellow")], [L.T("Matte"), L.T("Semi-gloss"), L.T("High gloss")], ["20kg×1", "5kg×4", "1kg×12"], [L.T("Nippon Paint"), L.T("Hempel"), L.T("Jotun"), "PPG", L.T("Carpoly")]], "lot-expiry"),
        Inv(L.T("Raw materials/Chemicals/Solvents"), L.T("Box"), "fifo", L.T("Chemicals"), L.T("Raw materials"), 120, 900, 2, [L.T("Thinner"), L.T("Absolute ethanol"), L.T("Acetone"), L.T("Isopropanol"), L.T("Ethyl acetate"), L.T("Xylene"), L.T("n-Hexane")],
            [[L.T("Industrial grade"), L.T("Analytical grade"), L.T("Chemically pure"), L.T("Electronic grade")], ["500ml×24", "2.5L×4", "20L×1"], [L.T("Sinopharm"), L.T("Xilong"), L.T("Aladdin"), L.T("Macklin")]], "lot-expiry"),
        Inv(L.T("Raw materials/Chemicals/Adhesives"), L.T("Box"), "fifo", L.T("Chemicals"), L.T("Raw materials"), 200, 1500, 2, [L.T("Structural adhesive"), L.T("Sealant"), L.T("Anaerobic adhesive"), L.T("Instant adhesive")],
            [[L.T("Two-component AB"), L.T("One-component")], ["50ml×20", "300ml×24", "1kg×6"], [L.T("Loctite"), L.T("Henkel"), L.T("Huitian"), "3M"]], "lot-expiry"),
        // Finished goods > Machine parts
        Inv(L.T("Finished goods/Machine parts/Bearings/Deep groove ball bearing"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 8, 380, 8, [L.T("Deep groove ball bearing")],
            [R("{0}", 6000, 6001, 6002, 6003, 6004, 6005, 6006, 6200, 6201, 6202, 6203, 6204, 6205, 6206, 6300, 6301, 6302, 6304, 6306, 6310), ["-2RS", "-ZZ", L.T("Open type")], ["P0", "P6", "P5"], [L.T("Renben"), L.T("HRB"), L.T("ZWZ"), "NSK"]]),
        Inv(L.T("Finished goods/Machine parts/Bearings/Tapered roller bearing"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 25, 900, 5, [L.T("Tapered roller bearing")],
            [R("{0}", 30202, 30203, 30204, 30205, 30206, 30207, 30208, 30209, 30210, 30212, 30215, 30305, 30306, 30308, 30310, 32004, 32005, 32006, 32007, 32008, 32010, 32210, 32212, 32216, 32220),
             ["P0", "P6"], ["C0", "C3"], [L.T("Renben"), L.T("HRB"), L.T("ZWZ"), L.T("LYC"), "TIMKEN", "SKF", "FAG"]]),
        Inv(L.T("Finished goods/Machine parts/Bearings/Self-aligning ball bearing"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 30, 700, 3, [L.T("Self-aligning ball bearing")],
            [R("{0}", 1200, 1204, 1205, 1206, 1207, 1208, 1209, 1210, 1212, 1305, 1306, 1308, 2204, 2205, 2206, 2207, 2208, 2209, 2210, 2212, 2216, 2220), ["", "K"], ["C0", "C3"], [L.T("Renben"), L.T("HRB"), L.T("ZWZ"), "SKF", "NSK", "FAG"]]),
        Inv(L.T("Finished goods/Machine parts/Gears/Spur gear"), L.T("Piece"), "standard", L.T("Finished goods"), L.T("Merchandise"), 40, 1200, 4, [L.T("Cylindrical spur gear")],
            [["m1", "m1.5", "m2", "m2.5", "m3", "m4"], R("z{0}", 20, 24, 30, 36, 40, 48, 60, 72, 80), [L.T("45# steel"), "40Cr", "20CrMnTi"], [L.T("Grade 6"), L.T("Grade 7"), L.T("Grade 8")], [L.T("Quenched and tempered"), L.T("Carburized and quenched"), L.T("Induction hardened")]]),
        Inv(L.T("Finished goods/Machine parts/Gears/Helical gear"), L.T("Piece"), "standard", L.T("Finished goods"), L.T("Merchandise"), 60, 1800, 3, [L.T("Cylindrical helical gear")],
            [["m1.5", "m2", "m2.5", "m3", "m4"], R("z{0}", 20, 25, 30, 40, 50, 60), ["15°", "20°"], ["40Cr", "20CrMnTi"], [L.T("Grade 6"), L.T("Grade 7")], [L.T("Carburized and quenched"), L.T("Induction hardened")]]),
        Inv(L.T("Finished goods/Machine parts/Fasteners/Bolts"), L.T("Box"), "average", L.T("Finished goods"), L.T("Merchandise"), 60, 600, 5, [L.T("Hex bolt"), L.T("Socket head bolt"), L.T("Flange bolt")],
            [["M6", "M8", "M10", "M12", "M14", "M16", "M20", "M24"], R("×{0}", 20, 25, 30, 40, 50, 60, 80, 100), [L.T("Grade 4.8"), L.T("Grade 8.8"), L.T("Grade 10.9"), "A2-70"]]),
        Inv(L.T("Finished goods/Machine parts/Fasteners/Nuts"), L.T("Box"), "average", L.T("Finished goods"), L.T("Merchandise"), 40, 400, 3, [L.T("Hex nut"), L.T("Flange nut"), L.T("Lock nut")],
            [["M6", "M8", "M10", "M12", "M16", "M20", "M24"], [L.T("Grade 4"), L.T("Grade 8"), L.T("Grade 10"), "A2-70"], [L.T("Galvanized"), L.T("Blackened"), L.T("Natural color")], [L.T("Jinyi"), L.T("Dongming"), L.T("Shangbiao")]]),
        // Finished goods > Complete machines
        Inv(L.T("Finished goods/Complete machines/Pumps"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 2800, 36000, 3, [L.T("ISG pipeline centrifugal pump"), L.T("IS single-stage centrifugal pump"), L.T("CDL multistage pump")],
            [["32-125", "40-160", "50-160", "65-200", "80-250", "100-200"], ["1.5kW", "3kW", "5.5kW", "11kW", "15kW"], [L.T("Cast iron"), L.T("Stainless steel 304")], [L.T("Southern"), L.T("Grundfos"), L.T("Xinjie"), L.T("Kaiquan")]], "serial-some"),
        Inv(L.T("Finished goods/Complete machines/Valves"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 120, 6800, 4, [L.T("Gate valve"), L.T("Ball valve"), L.T("Globe valve"), L.T("Butterfly valve"), L.T("Check valve")],
            [["Z41H-16C", "Q41F-16P", "J41H-25", "D71X-16", "H44H-16"], R("DN{0}", 25, 32, 40, 50, 65, 80, 100, 150, 200), [L.T("Cast steel"), L.T("Stainless steel"), L.T("Ductile iron")]]),
        Inv(L.T("Finished goods/Complete machines/Motors"), L.T("Piece"), "average", L.T("Finished goods"), L.T("Merchandise"), 900, 28000, 3, [L.T("YE3 three-phase induction motor"), L.T("YE4 ultra-high-efficiency motor")],
            [["0.75kW", "1.5kW", "2.2kW", "4kW", "7.5kW", "11kW", "18.5kW", "30kW", "55kW"], [L.T("2-pole"), L.T("4-pole"), L.T("6-pole")], ["B3", "B5", "B35"], [L.T("Siemens"), "ABB", L.T("Wolong"), L.T("Wannan")]], "serial-some"),
        // Electronics
        Inv(L.T("Electronics/Components/Resistors"), L.T("Box"), "average", L.T("Electronics"), L.T("Merchandise"), 20, 160, 4, [L.T("SMD resistor")],
            [["0402", "0603", "0805", "1206"], ["1Ω", "10Ω", "22Ω", "100Ω", "220Ω", "330Ω", "1kΩ", "2.2kΩ", "4.7kΩ", "10kΩ", "22kΩ", "47kΩ", "100kΩ", "1MΩ"], ["1%", "5%"], [L.T("Yageo"), L.T("Fenghua"), L.T("Uniroyal")], [L.T("5000 pcs/reel"), L.T("10000 pcs/reel")]]),
        Inv(L.T("Electronics/Components/Capacitors"), L.T("Box"), "average", L.T("Electronics"), L.T("Merchandise"), 30, 400, 4, [L.T("SMD capacitor"), L.T("Aluminum electrolytic capacitor"), L.T("Tantalum capacitor")],
            [["10pF", "100nF", "1μF", "10μF", "47μF", "100μF", "470μF"], ["16V", "25V", "50V", "100V"], [L.T("Murata"), L.T("Samsung"), L.T("Fenghua"), L.T("Nichicon")]]),
        Inv(L.T("Electronics/Components/Chips"), L.T("Piece"), "fifo", L.T("Electronics"), L.T("Merchandise"), 2, 260, 4, ["STM32F103C8T6", "STM32F407VGT6", "ESP32-WROOM-32", "GD32F303", "TPS54331", "LM2596S", "AMS1117-3.3", "CH340G", "MAX232", "NE555"],
            [[L.T("Original"), L.T("Industrial grade"), L.T("Automotive grade")], ["LQFP48", "LQFP100", "QFN32", "SOP8", "SOP16", "TSSOP20"], [L.T("Tape and reel"), L.T("Tray"), L.T("Bulk")]], "lot"),
        Inv(L.T("Electronics/Modules/Power modules"), L.T("Piece"), "average", L.T("Electronics"), L.T("Merchandise"), 45, 1600, 3, [L.T("Switching power supply"), L.T("DIN rail power supply"), L.T("DC-DC module")],
            [["S-50", "S-100", "S-200", "S-350", "NDR-120", "HDR-60"], ["-5V", "-12V", "-24V", "-48V"], [L.T("Mean Well"), L.T("Delta"), L.T("Mornsun")]]),
        Inv(L.T("Electronics/Modules/Sensors"), L.T("Piece"), "average", L.T("Electronics"), L.T("Merchandise"), 35, 3800, 3, [L.T("Inductive proximity switch"), L.T("Photoelectric sensor"), L.T("Pressure transmitter"), L.T("Temperature transmitter")],
            [["M8", "M12", "M18", "M30"], [L.T("NPN normally open"), L.T("PNP normally open"), "4-20mA"], [L.T("Omron"), L.T("Pepperl+Fuchs"), L.T("SICK"), L.T("Domestic-made")], [L.T("2 m cable"), L.T("5 m cable"), L.T("Plug type")]]),
        Inv(L.T("Electronics/Instruments/Test instruments"), L.T("Piece"), "specific", L.T("Electronics"), L.T("Merchandise"), 600, 68000, 2, [L.T("Digital oscilloscope"), L.T("Digital multimeter"), L.T("Infrared thermometer"), L.T("Ultrasonic thickness gauge"), L.T("Coating thickness gauge")],
            [[L.T("Entry level"), L.T("Standard model"), L.T("High precision")], ["Fluke", "Tektronix", L.T("UNI-T"), L.T("Tektronix")], ["Pro", "Plus", "X1", "X2", "S"], [L.T("Basic configuration"), L.T("Extended configuration")]], "serial"),
        // Office supplies (non-inventory)
        NonInv(L.T("Office supplies/Paper"), L.T("Box"), L.T("Office"), 80, 300, 2, [L.T("Copy paper"), L.T("Printing paper"), L.T("Sticky notes")],
            [["A4", "A3", "B5"], ["70g", "80g"], [L.T("Deli"), L.T("M&G"), L.T("Asia Symbol"), L.T("APP"), "UPM", "Double A"], [L.T("5 packs/box"), L.T("8 packs/box"), L.T("10 packs/box")], [L.T("Grade A"), L.T("Grade AA")]]),
        NonInv(L.T("Office supplies/Stationery"), L.T("Box"), L.T("Office"), 20, 260, 2, [L.T("Gel pen"), L.T("File folder"), L.T("Stapler"), L.T("Binder clip"), L.T("Notebook")],
            [[L.T("Black color"), L.T("Blue"), L.T("Red"), L.T("Mixed colors")], [L.T("Deli"), L.T("M&G"), L.T("Comix"), L.T("Kokuyo")], [L.T("10 pcs/box"), L.T("12 pcs/box"), L.T("24 pcs/box"), L.T("Single")]]),
        NonInv(L.T("Office supplies/Consumables"), L.T("Piece"), L.T("Office"), 60, 1200, 2, [L.T("Toner drum"), L.T("Ink cartridge"), L.T("Toner powder")],
            [["HP", "Canon", "Brother", L.T("Lenovo")], ["CF226A", "CRG-337", "TN-2325", "LT2451", "803XL"], [L.T("Black color"), L.T("Cyan"), L.T("Magenta"), L.T("Yellow")], [L.T("Standard capacity"), L.T("High capacity")], [L.T("Original"), L.T("Compatible")]]),
        // Packaging materials
        Inv(L.T("Packaging materials/Cartons"), L.T("Piece"), "average", L.T("Packaging"), L.T("Raw materials"), 1, 18, 2, [L.T("3-ply corrugated carton"), L.T("5-ply corrugated carton"), L.T("7-ply corrugated carton")],
            [["200×150×150", "300×200×200", "350×250×250", "400×300×300", "450×350×300", "500×400×400", "600×400×400", "700×500×500", "800×600×500"],
             [L.T("A flute"), L.T("B flute"), L.T("E flute"), L.T("AB flute"), L.T("BC flute")], [L.T("Regular"), L.T("Reinforced"), L.T("Moisture-proof")], [L.T("Unprinted"), L.T("Single-color print"), L.T("Color print")]]),
        NonInv(L.T("Packaging materials/Pallets"), L.T("Piece"), L.T("Auxiliary materials"), 45, 380, 1, [L.T("Wooden pallet"), L.T("Plastic pallet"), L.T("Fumigation-free pallet")],
            [["1200×1000", "1200×800", "1100×1100"], [L.T("Double-faced"), L.T("Single-faced"), L.T("Nine-foot")], [L.T("Dynamic load 1 t"), L.T("Dynamic load 1.5 t"), L.T("Dynamic load 2 t")], [L.T("Blue color"), L.T("Black"), L.T("Grey")]]),
        NonInv(L.T("Packaging materials/Stretch film"), L.T("Box"), L.T("Auxiliary materials"), 60, 260, 1, [L.T("PE stretch film"), L.T("Hand stretch film")],
            [["50cm", "45cm"], ["15μm", "20μm", "23μm"], [L.T("Transparent"), L.T("Black color")], ["2kg", "3kg", "5kg"], [L.T("Yongxin"), L.T("Datang"), L.T("Doublestar")]]),
        // Services
        Svc(L.T("Services/Installation"), L.T("hour"), "VAT6", 120, 600, 1, [L.T("Equipment installation"), L.T("Pipe installation"), L.T("Electrical installation"), L.T("Steel structure installation")], [[L.T("Standard"), L.T("Work at height"), L.T("Night rush")], [L.T("Junior technician"), L.T("Senior technician")], Regions]),
        Svc(L.T("Services/Repair"), L.T("hour"), "VAT6", 100, 500, 1, [L.T("Equipment repair"), L.T("Pump and valve repair"), L.T("Motor repair"), L.T("Instrument calibration")], [[L.T("On site"), L.T("Return to factory")], [L.T("Standard"), L.T("Rush")], Regions]),
        Svc(L.T("Services/Consulting"), L.T("hour"), "VAT6", 300, 2500, 1, [L.T("Technical consulting"), L.T("Process consulting"), L.T("Quality system consulting"), L.T("Energy-saving diagnosis")], [[L.T("Junior consultant"), L.T("Senior consultant"), L.T("Expert")], Regions]),
        Svc(L.T("Services/Training"), L.T("hour"), "VAT6", 200, 1500, 1, [L.T("Operation training"), L.T("Safety training"), L.T("Maintenance training"), L.T("PLC programming training"), L.T("Welding skills training")], [[L.T("On-site"), L.T("Online")], [L.T("Basic class"), L.T("Advanced class"), L.T("Certification class")], Regions]),
        Svc(L.T("Services/Transport"), L.T("Trip"), "VAT9", 200, 3000, 1, [L.T("Road transport"), L.T("Same-city delivery"), L.T("Cold chain transport")], [[L.T("East China"), L.T("South China"), L.T("North China"), L.T("Southwest")], [L.T("Full truckload"), L.T("Less than truckload")], Regions]),
    ]);

    /// Posting setup rows the generated items need (created only where missing).
    static void Setup(BcMaster m)
    {
        foreach (var (code, desc) in new[] { (L.T("Non-ferrous metals"), L.T("Non-ferrous metals such as copper and aluminum")), (L.T("Chemicals"), L.T("Chemical raw materials such as plastic resin, paint and solvents")), (L.T("Electronics"), L.T("Electronic components, modules and instruments")),
                     (L.T("Packaging"), L.T("Packaging materials such as cartons")), (L.T("Office"), L.T("Office supplies (not stocked)")), (L.T("Auxiliary materials"), L.T("Auxiliary materials such as packaging (not stocked)")) })
            if (m.GenProdGroups.All(g => g.Code != code)) GlOps.PutGroup(m, new("gen-prod", code, desc));
        foreach (var (code, desc) in new[] { (L.T("Raw materials"), L.T("Raw materials for production")), (L.T("Merchandise"), L.T("Goods that can be sold directly")) })
            if (m.InvGroups.All(g => g.Code != code)) GlOps.PutGroup(m, new("inventory", code, desc));
        foreach (var gp in new[] { L.T("Non-ferrous metals"), L.T("Chemicals"), L.T("Electronics"), L.T("Packaging") })
            foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), "" })
                if (!m.GeneralSetups.Any(g => g.GenBus == bus && g.GenProd == gp))
                    GlOps.PutGeneralSetup(m, new(bus, gp, bus == "" ? null : bus == L.T("Export") ? "600102" : "600101", "640101", "1401", "1901"));
        // Some generated items carry an indirect cost %: their purchases need overhead applied.
        if (m.Accounts.All(a => a.Code != "640190")) GlOps.AddAccount(m, new("640190", L.T("Overhead applied")));
        foreach (var gp in new[] { L.T("Steel"), L.T("Precious metals"), L.T("Finished goods"), L.T("Non-ferrous metals"), L.T("Chemicals"), L.T("Electronics"), L.T("Packaging") })
            foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), L.T("Import"), "" })
                if (m.GeneralSetups.FirstOrDefault(g => g.GenBus == bus && g.GenProd == gp) is { OverheadAppliedAccountId: 0 })
                    GlOps.PutGeneralSetup(m, new(bus, gp, OverheadApplied: "640190"));
        foreach (var (gp, purchase) in new[] { (L.T("Office"), "6602"), (L.T("Auxiliary materials"), "6601") })
            foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), "" })
                if (!m.GeneralSetups.Any(g => g.GenBus == bus && g.GenProd == gp))
                    GlOps.PutGeneralSetup(m, new(bus, gp, "600101", null, purchase, null));
        if (m.Taxes.All(t => t.Code != "VAT9"))
            GlOps.PutTax(m, new("VAT9", L.T("Domestic transport 9%"), 9, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S9"], PurchaseTags: ["P9"]));
        foreach (var leaf in Leaves)
            for (var i = 0; i < leaf.Path.Length; i++)
                if (m.Categories.All(c => c.Code != leaf.Path[i]))
                    GlOps.AddCategory(m, new(leaf.Path[i], i == 0 ? null : leaf.Path[i - 1], string.Join(" › ", leaf.Path.Take(i + 1))));
    }

    record Plan(Item Item, Leaf Leaf, decimal Cost);

    public static object Run(GlBook gl, BulkItemsReq r)
    {
        if (r.Count < 1 || r.Count > 50000) throw new ArgumentException(L.T("count must be between 1 and 50000"));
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
                // "serial-some": 40% serial numbers, the rest not tracked (a rule for generating data, not a tracking code).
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
            if (to < from) throw new ArgumentException(L.T("to is earlier than from"));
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
            m.Log(L.T("Item"), L.T("Bulk generated {0}", r.Count), L.T("Bulk generated"), null, L.T("Seed {0}, {1} documents", r.Seed, docs.Count), L.T("Added"));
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
        for (var n = 2; ; n++) if (m.ItemByName(L.T("{0} model {1}", b, n)) == null) return L.T("{0} model {1}", b, n);
    }

    record GenDoc(DateTime Date, string Type, int Seq, DocReq Req);

    static List<GenDoc> Movements(List<Plan> plans, Random rnd, DateTime from, DateTime to, decimal movers)
    {
        var docs = new List<GenDoc>();
        var days = Math.Max(0, (to - from).Days);
        DateTime Day(int lo, int hi) => from.AddDays(rnd.Next(lo, Math.Max(lo, hi) + 1));
        decimal Vary(decimal p) => Math.Round(p * (0.92m + 0.16m * (decimal)rnd.NextDouble()), 2, MidpointRounding.AwayFromZero);
        string Customer() => rnd.NextDouble() < 0.85 ? L.T("East China Machinery") : "Pacific Trading";
        void Add(DateTime d, string type, string? contact, List<LineReq> lines) =>
            docs.Add(new(d, type, docs.Count, new DocReq(type, d, contact, L.T("Main warehouse"), null, lines)));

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
                    if (x < 0.25) Add(Day(0, days), "purchase", L.T("Shanghai Steel Supply"), [new(i.Name, rnd.Next(1, 40), Vary(p.Cost), null, null, 0, 0, null)]);
                    break;
                default:
                    if (x >= (double)movers) break;
                    var bought = i.Unit == L.T("Ton") ? rnd.Next(5, 61) : i.Unit == L.T("Box") ? rnd.Next(20, 301) : rnd.Next(10, 201);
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
                    Add(pd, "purchase", L.T("Shanghai Steel Supply"), [line]);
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
