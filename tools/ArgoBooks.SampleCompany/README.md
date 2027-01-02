# Sample company builder

Turns `ArgoBooks/Resources/SampleCompanyData.xlsx` into the finished sample company file that ships inside the app. Opening the sample then copies that file instead of importing a spreadsheet, so a new user's first look doesn't wait on the spreadsheet libraries loading.

## When it runs

You don't run it yourself. Building `ArgoBooks` builds this tool and runs it, then embeds the file it writes. It runs again whenever the workbook or `ArgoBooks.Core` changes, and is skipped otherwise.

To change the sample company, edit the workbook or `SampleCompanyService` and build the app as usual. The workbook itself is not shipped.

## Running it by hand

```powershell
dotnet run --project tools/ArgoBooks.SampleCompany -- ArgoBooks/Resources/SampleCompanyData.xlsx "Sample Company.argo"
```

It exits 1 and prints one error per problem when the workbook has rows the importer can't fix itself, so a broken workbook fails the build and names the row.

## Sales tax

The workbook's Revenue and Expenses sheets name each row's tax code in a Tax Code column, from where the customer or supplier is: `CA:hst-on` for Ontario, `CA:gst-pst-bc` for goods sold to British Columbia, `CA:gst-bc-services` for services sold there, `CA:gst` for Alberta, `CA:export` for sales outside Canada, and `CA:none` for purchases from outside Canada. The Invoices and Payments sheets carry the same tax. Every customer with a company name has a tax number in its own country's format, so its sales abroad count as sales to a business and the Sales Tax page names no country where only businesses buy. The builder uses only the rules built into `ArgoBooks.Core`, never rules the build machine downloaded, so every machine builds the same sample. With those rules the sample gets its Canada Revenue Agency and British Columbia PST registrations, a code on every record, and a client lunch that claims back half its tax. A build without them leaves the records without codes, and the app gives them codes and a registration the first time the sample opens.

## What it does not do

It doesn't fetch exchange rates. The sample's dates move up to today each time it opens, so the rates are fetched for the moved dates then, as on any fresh install.
