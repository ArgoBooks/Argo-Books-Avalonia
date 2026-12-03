using ArgoBooks.Core.Services;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: ArgoBooks.SampleCompany <workbook.xlsx> <output.argo>");
    return 2;
}

var service = new SampleCompanyService(
    new FileService(new CompressionService(), new FooterService()),
    new SpreadsheetImportService());

var problems = await service.BuildAsync(args[0], args[1]);

// MSBuild reads lines in this shape as build errors, so a broken workbook stops the build and says where.
foreach (var problem in problems)
    Console.WriteLine($"{args[0]} : error SAMPLE001: {problem}");

return problems.Count == 0 ? 0 : 1;
