using ShopCart.Migrator;

// "migrate" aplica lo pendiente, "verify" comprueba que la base coincide con los archivos y "seed" crea los datos de demostración.
// Códigos de salida: 0 correcto, 1 problemas detectados (deriva, pendientes), 2 error de la herramienta.
return await MigratorCli.RunAsync(args, MigratorEnvironment.FromProcess(), Console.Out, Console.Error, CancellationToken.None);
