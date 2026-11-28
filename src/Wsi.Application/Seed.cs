using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Initial reference data (TZ section 7); runs once on an empty database.</summary>
public sealed class SeedService(IStore store, EntityWriter writer, RulesRegistry rules)
{
    private sealed record U(string Symbol, string Name, string Factor, bool Base = false);
    private sealed record Dim(string Key, string Name, U[] Units);
    private sealed record Attr(string Name, string Type, string? Dim = null, bool Key = false, string[]? Options = null, string? Unit = null);
    private sealed record Cat(string Name, string[] Aliases, Attr[]? Attrs = null, Cat[]? Kids = null, string? Mode = null, string? Uom = null);

    private static readonly Dim[] Dims =
    [
        new("R", "Опір", [new("mΩ", "міліом", "0.001"), new("Ω", "ом", "1", true), new("kΩ", "кілоом", "1000"), new("MΩ", "мегаом", "1000000")]),
        new("C", "Ємність", [new("pF", "пікофарад", "0.000000000001"), new("nF", "нанофарад", "0.000000001"), new("µF", "мікрофарад", "0.000001"), new("mF", "мілофарад", "0.001"), new("F", "фарад", "1", true)]),
        new("L", "Індуктивність", [new("nH", "наногенрі", "0.000000001"), new("µH", "мікрогенрі", "0.000001"), new("mH", "мілігенрі", "0.001"), new("H", "генрі", "1", true)]),
        new("V", "Напруга", [new("mV", "мілівольт", "0.001"), new("V", "вольт", "1", true), new("kV", "кіловольт", "1000")]),
        new("I", "Струм", [new("µA", "мікроампер", "0.000001"), new("mA", "міліампер", "0.001"), new("A", "ампер", "1", true)]),
        new("P", "Потужність", [new("mW", "міліват", "0.001"), new("W", "ват", "1", true), new("kW", "кіловат", "1000")]),
        new("F", "Частота", [new("Hz", "герц", "1", true), new("kHz", "кілогерц", "1000"), new("MHz", "мегагерц", "1000000"), new("GHz", "гігагерц", "1000000000")]),
        new("LEN", "Довжина", [new("µm", "мікрометр", "0.001"), new("mm", "міліметр", "1", true), new("cm", "сантиметр", "10"), new("m", "метр", "1000"), new("in", "дюйм", "25.4")]),
        new("AREA", "Площа", [new("mm²", "квадратний міліметр", "1", true)]),
        new("CHG", "Заряд", [new("mAh", "міліампер-година", "1", true), new("Ah", "ампер-година", "1000")]),
        new("EN", "Енергія", [new("mWh", "мілват-година", "0.001"), new("Wh", "ват-година", "1", true), new("kWh", "кіловат-година", "1000")]),
        new("MASS", "Маса", [new("mg", "міліграм", "0.001"), new("g", "грам", "1", true), new("kg", "кілограм", "1000")]),
        new("VOL", "Об'єм", [new("ml", "мілілітр", "1", true), new("l", "літр", "1000")]),
        new("TEMP", "Температура", [new("°C", "градус Цельсія", "1", true)]),
    ];

    private static readonly (string Symbol, string Name, bool Fraction)[] Uoms =
    [
        ("шт", "штука", false), ("м", "метр", true), ("г", "грам", true), ("кг", "кілограм", true), ("мл", "мілілітр", true),
        ("пара", "пара", false), ("комплект", "комплект", false), ("рулон", "рулон", false), ("уп.", "упаковка", false),
    ];

    private static Attr N(string name, string dim, bool key = false, string? unit = null) => new(name, "number", dim, key, null, unit);
    private static Attr E(string name, bool key, params string[] opts) => new(name, "enum", null, key, opts);
    private static Attr T(string name, bool key = false) => new(name, "text", null, key);
    private static Attr I(string name, bool key = false) => new(name, "integer", null, key);
    private static Attr B(string name) => new(name, "boolean");

    private static readonly Cat[] Tree =
    [
        new("Пасивні компоненти", ["Passive components"], Kids:
        [
            new("Резистори", ["resistors"], [N("Опір", "R", true), E("Допуск", false, "0.1%", "0.5%", "1%", "2%", "5%", "10%"), N("Потужність", "P"), E("Корпус", false, "0402", "0603", "0805", "1206", "2512", "THT")]),
            new("Конденсатори", ["capacitors"], [N("Ємність", "C", true), N("Напруга", "V", true), E("Тип", false, "керамічний", "електролітичний", "танталовий", "плівковий", "суперконденсатор"), E("Корпус", false, "0402", "0603", "0805", "1206", "THT", "SMD-електроліт")]),
            new("Котушки та дроселі", ["inductors", "chokes"], [N("Індуктивність", "L", true), N("Струм", "I")]),
        ]),
        new("Напівпровідники", ["Semiconductors"], Kids:
        [
            new("Діоди", ["diodes"], [E("Тип", true, "випрямний", "Шотткі", "стабілітрон", "TVS", "світлодіод"), N("Макс. напруга", "V"), N("Макс. струм", "I")]),
            new("Транзистори", ["transistors"], [E("Тип", true, "BJT NPN", "BJT PNP", "MOSFET N", "MOSFET P", "IGBT"), N("Макс. напруга", "V"), N("Макс. струм", "I"), T("Корпус")]),
            new("Мікросхеми", ["ICs"], [T("Функція", true), T("Корпус")]),
        ]),
        new("Мікроконтролери та плати", ["MCU and dev boards"], [N("Логіка (напруга)", "V")], Kids:
        [
            new("ESP", ["ESP32", "ESP8266"], [E("Чип", true, "ESP8266", "ESP32", "ESP32-S2", "ESP32-S3", "ESP32-C3", "ESP32-C6", "ESP32-H2"), T("Flash"), E("USB", false, "немає", "micro-USB", "USB-C"), E("Антена", false, "PCB", "керамічна", "зовнішня u.FL")]),
            new("Arduino та сумісні", ["Arduino"], [T("Чип")]),
            new("STM32", ["STM32"], [T("Чип")]),
            new("RP2040 / RP2350", ["Raspberry Pi Pico"], [T("Чип")]),
            new("Raspberry Pi та SBC", ["Raspberry Pi"], [T("Модель")]),
            new("Інші плати", ["Other boards"], [T("Чип")]),
        ]),
        new("Модулі", ["Modules"], Kids:
        [
            new("Датчики", ["sensors"], [T("Вимірює", true), E("Інтерфейс", false, "I2C", "SPI", "UART", "аналоговий", "1-Wire", "цифровий")]),
            new("Дисплеї", ["displays"], [N("Діагональ", "LEN", true, "in"), T("Роздільність"), E("Інтерфейс", false, "I2C", "SPI", "UART", "паралельний", "HDMI")]),
            new("Бездротові модулі й антени", ["wireless", "antennas"], [N("Частота", "F", true), E("Тип", false, "модуль", "антена", "адаптер")]),
            new("DC-DC та зарядні модулі", ["DC-DC", "chargers"], [N("Вхід макс.", "V"), N("Вихід", "V"), N("Макс. струм", "I", true)]),
        ]),
        new("Живлення", ["Power"], Kids:
        [
            new("Акумулятори та комірки", ["batteries", "cells"], [E("Хімія", true, "Li-ion", "LiFePO4", "LiPo", "NiMH", "NiCd", "свинцево-кислотний", "одноразовий"), N("Ємність", "CHG", true), N("Номінальна напруга", "V"), E("Типорозмір", false, "18650", "21700", "26650", "14500", "AA", "AAA", "9V", "CR2032", "інший"), N("Макс. струм розряду", "I")]),
            new("BMS", ["BMS", "battery protection"], [I("Кількість S", true), E("Хімія", false, "Li-ion", "LiFePO4", "LiPo"), N("Макс. струм розряду", "I", true), E("Балансування", false, "немає", "пасивне", "активне"), B("Комунікація (UART/BT)")]),
            new("Блоки живлення та зарядні", ["PSU", "chargers"], [N("Вихід", "V"), N("Макс. струм", "I"), N("Потужність", "P", true)]),
        ]),
        new("Дроти, роз'єми", ["Wires and connectors"], Kids:
        [
            new("Дроти й кабелі", ["wire", "cable"], [N("Перетин", "AREA", true), E("Тип", false, "одножильний", "багатожильний", "силіконовий", "екранований", "шлейф"), T("Колір")], Uom: "м"),
            new("Термоусадка", ["heat shrink"], [N("Діаметр до усадки", "LEN", true), N("Діаметр після усадки", "LEN"), E("Коефіцієнт", false, "2:1", "3:1", "4:1"), T("Колір")], Uom: "м"),
            new("Роз'єми", ["connectors"], [T("Тип", true), I("Кількість контактів"), N("Крок", "LEN")]),
            new("Клеми та наконечники", ["terminals"], [T("Тип")]),
        ]),
        new("Комутація", ["Switching"], Kids:
        [
            new("Перемикачі та кнопки", ["switches", "buttons"], [E("Тип", true, "кнопка", "тумблер", "повзунковий", "кулісний", "ротаційний"), N("Макс. струм", "I"), N("Макс. напруга", "V")]),
            new("Реле", ["relays"], [N("Напруга котушки", "V"), N("Макс. струм комутації", "I")]),
        ]),
        new("Охолодження", ["Cooling"], Kids:
        [
            new("Радіатори", ["heatsinks"], [T("Матеріал")]),
            new("Вентилятори", ["fans"], [N("Розмір", "LEN", true), N("Напруга", "V")]),
            new("Термопаста й прокладки", ["thermal paste", "thermal pads"]),
        ]),
        new("Механіка та кріплення", ["Mechanical and fasteners"], Kids:
        [
            new("Гвинти", ["screws"], [T("Різьба", true), N("Довжина", "LEN"), E("Тип голівки", false, "циліндрична", "потайна", "напівкругла", "шестигранна"), T("Матеріал")]),
            new("Гайки й шайби", ["nuts", "washers"]),
            new("Стійки", ["standoffs"], [T("Різьба"), N("Довжина", "LEN")]),
        ]),
        new("3D-друк", ["3D printing"], Kids:
        [
            new("Філамент", ["filament"], [E("Матеріал", true, "PLA", "PETG", "ABS", "ASA", "TPU", "Nylon", "інший"), N("Діаметр", "LEN"), T("Колір"), N("Вага", "MASS")]),
            new("Сопла та запчастини принтера", ["nozzles", "printer parts"]),
        ]),
        new("Інструменти", ["Tools"], Mode: "unit", Kids:
        [
            new("Паяння", ["soldering"]), new("Вимірювальні", ["measuring"]), new("Ручні", ["hand tools"]), new("Електроінструмент", ["power tools"]),
        ]),
        new("Витратні матеріали", ["Consumables"], Kids:
        [
            new("Припій і флюс", ["solder", "flux"]), new("Клеї й герметики", ["glue", "sealants"]),
            new("Стрічки", ["tapes"]), new("Хімія", ["chemicals"]),
        ]),
        new("Інше", ["Other"]),
    ];

    public async Task RunAsync(CancellationToken ct)
    {
        await store.WriteAsync(async tx =>
        {
            if (await tx.GetMetaAsync("seeded") is not null) return 0;
            OpContext c = new() { Tx = tx, Actor = ActorContext.System("seed"), OccurredAt = tx.Now, Writer = writer, Rules = rules };
            Dictionary<string, Guid> dimIds = new();
            Dictionary<string, Guid> unitIds = new();
            foreach (Dim d in Dims)
            {
                Guid dimId = Ids.New();
                dimIds[d.Key] = dimId;
                Guid baseUnit = Ids.New();
                Guid[] ids = d.Units.Select(u => u.Base ? baseUnit : Ids.New()).ToArray();
                await writer.CreateAsync(c, EntityTypes.Dimension, dimId,
                    new JsonObject { ["name"] = d.Name, ["baseUnitId"] = Fmt.G(baseUnit) });
                for (int i = 0; i < d.Units.Length; i++)
                {
                    unitIds[$"{d.Key}:{d.Units[i].Symbol}"] = ids[i];
                    await writer.CreateAsync(c, EntityTypes.MeasureUnit, ids[i], new JsonObject
                    {
                        ["dimensionId"] = Fmt.G(dimId), ["symbol"] = d.Units[i].Symbol, ["name"] = d.Units[i].Name, ["factor"] = d.Units[i].Factor,
                    });
                }
            }
            Dictionary<string, Guid> uomIds = new();
            foreach ((string symbol, string name, bool fraction) in Uoms)
            {
                Guid id = Ids.New();
                uomIds[symbol] = id;
                await writer.CreateAsync(c, EntityTypes.Uom, id, new JsonObject { ["symbol"] = symbol, ["name"] = name, ["allowFraction"] = fraction });
            }
            foreach (Cat cat in Tree) await CreateCategoryAsync(c, cat, null, dimIds, unitIds, uomIds);
            await tx.SetMetaAsync("seeded", Fmt.Ts(tx.Now));
            return 0;
        }, ct);
    }

    private async Task CreateCategoryAsync(OpContext c, Cat cat, Guid? parent, Dictionary<string, Guid> dims,
        Dictionary<string, Guid> units, Dictionary<string, Guid> uoms)
    {
        Guid id = Ids.New();
        await writer.CreateAsync(c, EntityTypes.Category, id, new JsonObject
        {
            ["name"] = cat.Name, ["parentId"] = JsonX.FromGuid(parent), ["aliases"] = JsonX.ArrayOf(cat.Aliases),
            ["defaultTrackingMode"] = cat.Mode, ["defaultUomId"] = cat.Uom is null ? null : Fmt.G(uoms[cat.Uom]),
        });
        int order = 10;
        foreach (Attr a in cat.Attrs ?? [])
        {
            JsonArray opts = new();
            int o = 10;
            foreach (string label in a.Options ?? [])
            {
                opts.Add(new JsonObject { ["id"] = Fmt.G(Ids.New()), ["label"] = label, ["sortOrder"] = o });
                o += 10;
            }
            await writer.CreateAsync(c, EntityTypes.AttributeDef, Ids.New(), new JsonObject
            {
                ["categoryId"] = Fmt.G(id), ["name"] = a.Name, ["dataType"] = a.Type,
                ["dimensionId"] = a.Dim is null ? null : Fmt.G(dims[a.Dim]),
                ["defaultUnitId"] = a.Unit is null ? null : Fmt.G(units[$"{a.Dim}:{a.Unit}"]),
                ["options"] = opts, ["isKey"] = a.Key, ["sortOrder"] = order,
            });
            order += 10;
        }
        foreach (Cat kid in cat.Kids ?? []) await CreateCategoryAsync(c, kid, id, dims, units, uoms);
    }
}
