namespace ShopCart.Migrator.Seeding;

internal sealed record DemoVariant(
    string Sku, string Size, string Price, int Stock, string? Flavour = null, int UnitsPerPack = 1, string? SharesStockWith = null);

internal sealed record DemoProduct(string Name, string Description, byte LeadTimeDays, DemoVariant[] Variants);

internal sealed record DemoCategory(string Name, string Description, DemoProduct[] Products);

internal sealed record DemoCoupon(
    string Code, string Type, string Value, string MinimumAmount, int StartsInDays, int EndsInDays,
    int? TotalUsageLimit, int? PerCustomerUsageLimit, string? Category);

internal sealed record DemoBranch(string Name, string Line1, string Municipality, string Department, string Phone, string OpeningHours);

internal sealed record DemoBankAccount(string BankName, string AccountType, string AccountNumber, string HolderName, string Instructions);

/// <summary>
/// El catálogo de la tienda de demostración: su contenido es dato en español (ADR-0024). Los importes van como texto y se convierten en
/// SQL a DECIMAL(18,2). Los empaques que comparten existencia nombran una variante anterior del mismo producto.
/// </summary>
internal static class DemoCatalogueData
{
    public const string AttributeSize = "Tamaño";
    public const string AttributeFlavour = "Sabor";
    public const string StockReason = "Existencias iniciales de demostración";

    public static readonly DemoCategory[] Categories =
    [
        new("Pasteles", "Pasteles para celebrar, por porciones, hechos por encargo.",
        [
            new("Pastel Tres Leches", "Bizcocho esponjoso bañado en tres leches con merengue.", 1,
            [
                new("PAS-3L-06", "6 porciones", "145.00", 12, Flavour: "Tres leches"),
                new("PAS-3L-12", "12 porciones", "260.00", 8, Flavour: "Tres leches"),
            ]),
            new("Pastel Chocolate", "Capas de bizcocho de chocolate con ganache oscuro.", 2,
            [
                new("PAS-CHO-12", "12 porciones", "275.00", 10, Flavour: "Chocolate"),
                new("PAS-CHO-24", "24 porciones", "480.00", 6, Flavour: "Chocolate"),
            ]),
            new("Pastel Red Velvet", "Bizcocho rojo aterciopelado con crema de queso.", 2,
            [
                new("PAS-RV-06", "6 porciones", "175.00", 10, Flavour: "Red velvet"),
                new("PAS-RV-12", "12 porciones", "320.00", 7, Flavour: "Red velvet"),
            ]),
            new("Pastel de Zanahoria", "Con nueces y canela, cubierto de crema de queso.", 2,
            [
                new("PAS-ZAN-06", "6 porciones", "150.00", 10, Flavour: "Zanahoria"),
                new("PAS-ZAN-12", "12 porciones", "280.00", 6, Flavour: "Zanahoria"),
            ]),
            new("Pastel de Vainilla con Fresas", "Vainilla suave con crema batida y fresas frescas.", 1,
            [
                new("PAS-VFR-06", "6 porciones", "140.00", 10, Flavour: "Vainilla"),
                new("PAS-VFR-12", "12 porciones", "255.00", 6, Flavour: "Vainilla"),
            ]),
            new("Pastel Moka", "Bizcocho de café con crema de moka y chocolate.", 2,
            [
                new("PAS-MOK-12", "12 porciones", "285.00", 6),
                new("PAS-MOK-24", "24 porciones", "495.00", 0),
            ]),
            new("Pastel Selva Negra", "Chocolate, cerezas y crema chantilly.", 2,
            [
                new("PAS-SEL-12", "12 porciones", "300.00", 6, Flavour: "Chocolate"),
                new("PAS-SEL-24", "24 porciones", "520.00", 4, Flavour: "Chocolate"),
            ]),
            new("Pastel de Tiramisú", "Capas de bizcocho de café y crema de mascarpone.", 2,
            [
                new("PAS-TIR-06", "6 porciones", "185.00", 8),
                new("PAS-TIR-12", "12 porciones", "340.00", 5),
            ]),
            new("Pastel de Frutas", "Crema pastelera y frutas de temporada sobre bizcocho de vainilla.", 1,
            [
                new("PAS-FRU-06", "6 porciones", "155.00", 8, Flavour: "Vainilla"),
                new("PAS-FRU-12", "12 porciones", "290.00", 5, Flavour: "Vainilla"),
            ]),
            new("Pastel de Queso", "Estilo horneado, con base de galleta y mermelada de fresa.", 1,
            [
                new("PAS-QUE-06", "6 porciones", "165.00", 8),
                new("PAS-QUE-12", "12 porciones", "300.00", 5),
            ]),
            new("Pastel de Elote", "Dulce y húmedo, con elote tierno de la costa.", 1,
            [
                new("PAS-ELO-06", "6 porciones", "120.00", 10),
                new("PAS-ELO-12", "12 porciones", "220.00", 6),
            ]),
            new("Pastel de Coco", "Bizcocho con coco rallado y crema de coco.", 2,
            [
                new("PAS-COC-06", "6 porciones", "150.00", 8, Flavour: "Coco"),
                new("PAS-COC-12", "12 porciones", "275.00", 5, Flavour: "Coco"),
            ]),
        ]),
        new("Cupcakes", "Cupcakes en cajas listas para regalar.",
        [
            new("Cupcakes Red Velvet", "Con corona de crema de queso.", 1,
            [
                new("CUP-RV-06", "Caja de 6", "90.00", 30, Flavour: "Red velvet"),
                new("CUP-RV-12", "Caja de 12", "170.00", 20, Flavour: "Red velvet"),
            ]),
            new("Cupcakes de Vainilla", "Clásicos, con betún de mantequilla.", 0,
            [
                new("CUP-VAI-06", "Caja de 6", "75.00", 30, Flavour: "Vainilla"),
                new("CUP-VAI-12", "Caja de 12", "140.00", 20, Flavour: "Vainilla"),
            ]),
            new("Cupcakes de Chocolate", "Con relleno de ganache y betún de chocolate.", 0,
            [
                new("CUP-CHO-06", "Caja de 6", "80.00", 30, Flavour: "Chocolate"),
                new("CUP-CHO-12", "Caja de 12", "150.00", 20, Flavour: "Chocolate"),
            ]),
            new("Cupcakes de Zanahoria", "Con nueces y crema de queso.", 1,
            [
                new("CUP-ZAN-06", "Caja de 6", "85.00", 24, Flavour: "Zanahoria"),
                new("CUP-ZAN-12", "Caja de 12", "160.00", 16, Flavour: "Zanahoria"),
            ]),
            new("Cupcakes de Limón", "Frescos, con betún de limón.", 1,
            [
                new("CUP-LIM-06", "Caja de 6", "80.00", 24),
                new("CUP-LIM-12", "Caja de 12", "150.00", 16),
            ]),
            new("Cupcakes de Fresa", "Con trozos de fresa y betún rosado.", 1,
            [
                new("CUP-FRE-06", "Caja de 6", "80.00", 0),
            ]),
            new("Cupcakes de Oreo", "Con galleta triturada y crema de vainilla.", 1,
            [
                new("CUP-ORE-06", "Caja de 6", "95.00", 24),
                new("CUP-ORE-12", "Caja de 12", "180.00", 16),
            ]),
            new("Cupcakes de Dulce de Leche", "Rellenos de dulce de leche.", 1,
            [
                new("CUP-DDL-06", "Caja de 6", "90.00", 24),
            ]),
            new("Cupcakes de Café", "Con betún suave de café.", 1,
            [
                new("CUP-CAF-06", "Caja de 6", "85.00", 24),
            ]),
            new("Cupcakes de Coco", "Cubiertos de coco tostado.", 1,
            [
                new("CUP-COC-06", "Caja de 6", "85.00", 24, Flavour: "Coco"),
                new("CUP-COC-12", "Caja de 12", "160.00", 16, Flavour: "Coco"),
            ]),
        ]),
        new("Galletas", "Galletas horneadas cada mañana, en bolsas.",
        [
            new("Galletas de avena", "Con pasas y canela.", 0,
            [
                new("GAL-AVE-12", "Bolsa de 12", "45.00", 60),
            ]),
            new("Galletas con Chispas de Chocolate", "Crujientes por fuera, suaves por dentro.", 0,
            [
                new("GAL-CHI-12", "Bolsa de 12", "55.00", 60, Flavour: "Chocolate"),
                new("GAL-CHI-24", "Bolsa de 24", "100.00", 40, Flavour: "Chocolate"),
            ]),
            new("Galletas de Mantequilla", "Receta tradicional, con un toque de vainilla.", 0,
            [
                new("GAL-MAN-12", "Bolsa de 12", "50.00", 60, Flavour: "Vainilla"),
                new("GAL-MAN-24", "Bolsa de 24", "90.00", 40, Flavour: "Vainilla"),
            ]),
            new("Galletas de Jengibre", "Especiadas, con un borde de azúcar.", 0,
            [
                new("GAL-JEN-12", "Bolsa de 12", "50.00", 50),
            ]),
            new("Polvorones", "Deshacen en la boca, con almendra molida.", 0,
            [
                new("GAL-POL-12", "Bolsa de 12", "60.00", 50),
                new("GAL-POL-24", "Bolsa de 24", "110.00", 30),
            ]),
            new("Galletas de Limón", "Con ralladura de limón y glaseado.", 0,
            [
                new("GAL-LIM-12", "Bolsa de 12", "50.00", 50),
            ]),
            new("Galletas de Almendra", "Con láminas de almendra tostada.", 1,
            [
                new("GAL-ALM-12", "Bolsa de 12", "70.00", 40),
            ]),
            new("Alfajores", "Rellenos de dulce de leche y bañados en coco.", 1,
            [
                new("GAL-ALF-12", "Bolsa de 12", "75.00", 40),
                new("GAL-ALF-24", "Bolsa de 24", "140.00", 24),
            ]),
            new("Galletas de Coco", "Con coco rallado, doradas.", 0,
            [
                new("GAL-COC-12", "Bolsa de 12", "50.00", 50, Flavour: "Coco"),
            ]),
            new("Galletas Decoradas", "Decoradas a mano con glasé, por encargo.", 2,
            [
                new("GAL-DEC-06", "Bolsa de 6", "85.00", 24),
                new("GAL-DEC-12", "Bolsa de 12", "160.00", 16),
            ]),
        ]),
        new("Pan dulce", "Pan dulce tradicional, recién horneado.",
        [
            new("Conchas", "Suaves, con cubierta de azúcar de colores.", 0,
            [
                new("PAN-CON-06", "Bolsa de 6", "30.00", 780, UnitsPerPack: 6),
                new("PAN-CON-12", "Docena", "55.00", 0, UnitsPerPack: 12, SharesStockWith: "PAN-CON-06"),
            ]),
            new("Cuernitos", "De hojaldre, con mantequilla.", 0,
            [
                new("PAN-CUE-06", "Bolsa de 6", "30.00", 780, UnitsPerPack: 6),
                new("PAN-CUE-12", "Docena", "55.00", 0, UnitsPerPack: 12, SharesStockWith: "PAN-CUE-06"),
            ]),
            new("Champurradas", "Crujientes, con ajonjolí, para acompañar el café.", 0,
            [
                new("PAN-CHA-12", "Docena", "35.00", 600, UnitsPerPack: 12),
                new("PAN-CHA-06", "Bolsa de 6", "19.00", 0, UnitsPerPack: 6, SharesStockWith: "PAN-CHA-12"),
            ]),
            new("Pan de Yema", "Dorado y esponjoso, con yema de huevo.", 0,
            [
                new("PAN-YEM-06", "Bolsa de 6", "28.00", 780, UnitsPerPack: 6),
                new("PAN-YEM-12", "Docena", "50.00", 0, UnitsPerPack: 12, SharesStockWith: "PAN-YEM-06"),
            ]),
            new("Quesadilla Guatemalteca", "Con queso y ajonjolí, para el café de la tarde.", 1,
            [
                new("PAN-QUE-UN", "Unidad", "95.00", 16),
            ]),
            new("Rosquillas", "De masa de maíz, con canela y azúcar.", 0,
            [
                new("PAN-ROS-12", "Docena", "40.00", 40),
            ]),
            new("Pan de Banano", "Húmedo, con banano maduro y nueces.", 1,
            [
                new("PAN-BAN-UN", "Unidad", "45.00", 20),
            ]),
            new("Empanadas de Manjar", "Rellenas de manjar y espolvoreadas con azúcar.", 0,
            [
                new("PAN-EMP-06", "Bolsa de 6", "48.00", 600, UnitsPerPack: 6),
                new("PAN-EMP-12", "Docena", "90.00", 0, UnitsPerPack: 12, SharesStockWith: "PAN-EMP-06"),
            ]),
            new("Semitas", "Con relleno de piña y canela.", 0,
            [
                new("PAN-SEM-06", "Bolsa de 6", "32.00", 780, UnitsPerPack: 6),
                new("PAN-SEM-12", "Docena", "58.00", 0, UnitsPerPack: 12, SharesStockWith: "PAN-SEM-06"),
            ]),
            new("Pan de Molde Artesanal", "De miga suave, ideal para el desayuno.", 1,
            [
                new("PAN-MOL-UN", "Unidad", "38.00", 24),
            ]),
        ]),
        new("Postres fríos", "Postres que se sirven fríos, en porción o para compartir.",
        [
            new("Flan de Vainilla", "Con caramelo, cremoso.", 1,
            [
                new("POS-FLA-IN", "Individual", "25.00", 40, Flavour: "Vainilla"),
                new("POS-FLA-06", "Para 6", "130.00", 12, Flavour: "Vainilla"),
            ]),
            new("Gelatina de Mosaico", "De colores, con leche condensada.", 1,
            [
                new("POS-GEL-06", "Para 6", "85.00", 16),
                new("POS-GEL-12", "Para 12", "160.00", 10),
            ]),
            new("Mousse de Chocolate", "Ligero, con chocolate semiamargo.", 1,
            [
                new("POS-MOU-IN", "Individual", "28.00", 40, Flavour: "Chocolate"),
                new("POS-MOU-06", "Para 6", "150.00", 12, Flavour: "Chocolate"),
            ]),
            new("Cheesecake Individual", "Con salsa de frutos rojos.", 1,
            [
                new("POS-CHE-IN", "Individual", "32.00", 40),
                new("POS-CHE-06", "Para 6", "175.00", 10),
            ]),
            new("Tres Leches en Vaso", "La versión individual del clásico.", 1,
            [
                new("POS-TLV-IN", "Individual", "30.00", 40, Flavour: "Tres leches"),
            ]),
            new("Arroz con Leche", "Con canela y pasas.", 1,
            [
                new("POS-ARR-IN", "Individual", "20.00", 40),
                new("POS-ARR-06", "Para 6", "105.00", 12),
            ]),
            new("Panna Cotta", "Con coulis de fresa.", 1,
            [
                new("POS-PAN-IN", "Individual", "30.00", 30, Flavour: "Vainilla"),
            ]),
            new("Tiramisú en Vaso", "Con café y mascarpone.", 1,
            [
                new("POS-TIV-IN", "Individual", "35.00", 30),
            ]),
            new("Helado Artesanal de Vainilla", "Hecho con vainas de vainilla.", 1,
            [
                new("POS-HEL-LT", "1 litro", "120.00", 12, Flavour: "Vainilla"),
            ]),
        ]),
        new("Temporada", "Productos que solo se hornean en su fecha.",
        [
            new("Rosca de Reyes", "Con frutas cristalizadas y el muñeco escondido.", 2,
            [
                new("TEM-ROS-06", "6 porciones", "140.00", 10),
                new("TEM-ROS-12", "12 porciones", "250.00", 6),
            ]),
            new("Panettone", "Esponjoso, con frutas confitadas y pasas.", 2,
            [
                new("TEM-PAN-UN", "Unidad", "185.00", 12),
            ]),
            new("Torrejas", "En miel de panela, para Semana Santa.", 1,
            [
                new("TEM-TOR-06", "Para 6", "95.00", 16),
            ]),
            new("Buñuelos", "Fritos, con miel de canela.", 1,
            [
                new("TEM-BUN-12", "Docena", "70.00", 24),
            ]),
            new("Pastel de Calabaza", "Con especias y crema batida.", 2,
            [
                new("TEM-CAL-06", "6 porciones", "160.00", 8),
                new("TEM-CAL-12", "12 porciones", "290.00", 5),
            ]),
            new("Galletas de Navidad", "Con formas de la temporada.", 1,
            [
                new("TEM-GNA-12", "Bolsa de 12", "80.00", 24),
            ]),
            new("Pastel del Día de la Madre", "Decorado con flores de azúcar.", 2,
            [
                new("TEM-MAD-12", "12 porciones", "310.00", 6),
                new("TEM-MAD-24", "24 porciones", "540.00", 4),
            ]),
            new("Pastel de San Valentín", "Con forma de corazón y relleno de frambuesa.", 2,
            [
                new("TEM-SVA-06", "6 porciones", "190.00", 0),
            ]),
            new("Pan Dulce de Temporada", "Surtido con los sabores del mes.", 0,
            [
                new("TEM-PDT-12", "Docena", "65.00", 30),
            ]),
        ]),
    ];

    // Uno por cada mensaje de RF-05: vigente, de una categoría, de un solo uso y vencido
    public static readonly DemoCoupon[] Coupons =
    [
        new("WELCOME10", "Percentage", "10.00", "100.00", -1, 365, null, 1, null),
        new("CAKES25", "FixedAmount", "25.00", "0.00", -1, 365, null, null, "Pasteles"),
        new("SOLDOUT", "Percentage", "15.00", "0.00", -1, 365, 1, null, null),
        new("EXPIRED", "Percentage", "10.00", "0.00", -120, -30, null, null, null),
    ];

    public static readonly DemoBranch[] Branches =
    [
        new("Sucursal Centro", "6a avenida 10-20, zona 1", "Guatemala", "Guatemala", "2222-1111", "Lunes a sábado de 8:00 a 18:00"),
        new("Sucursal Zona 10", "12 calle 3-40, zona 10", "Guatemala", "Guatemala", "2333-2222", "Lunes a domingo de 9:00 a 19:00"),
    ];

    // Cuentas ficticias, marcadas como de ejemplo para que nadie deposite de verdad
    public static readonly DemoBankAccount[] BankAccounts =
    [
        new("Banco de Ejemplo", "Checking", "0000-000001-1", "Pastelería", "Cuenta ficticia de demostración: no realice depósitos reales."),
        new("Banco de Ejemplo", "Savings", "0000-000002-1", "Pastelería", "Cuenta ficticia de demostración: no realice depósitos reales."),
    ];
}
