using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

/// <summary>
/// Factory for creating default invoice templates.
/// </summary>
public static class InvoiceTemplateFactory
{
    /// <summary>Adds each built-in template the company is missing; they are the same every time, so adding them leaves nothing to save.</summary>
    public static void EnsureDefaults(CompanyData data)
    {
        foreach (var template in CreateDefaultTemplates())
        {
            if (data.InvoiceTemplates.All(t => t.Id != template.Id))
                data.InvoiceTemplates.Add(template);
        }
    }

    /// <summary>The template a new invoice starts with: the one marked default, else the first by name.</summary>
    public static InvoiceTemplate? DefaultFor(CompanyData data)
    {
        EnsureDefaults(data);
        var byName = data.InvoiceTemplates.OrderBy(t => t.Name).ToList();
        return byName.FirstOrDefault(t => t.IsDefault) ?? byName.FirstOrDefault();
    }

    /// <summary>The template an invoice is sent again with: the one the customer first received, else the company's default, else a built-in one.</summary>
    public static InvoiceTemplate TemplateOf(Invoice invoice, CompanyData data)
    {
        var template = (!string.IsNullOrEmpty(invoice.TemplateId)
                ? data.InvoiceTemplates.FirstOrDefault(t => t.Id == invoice.TemplateId)
                : null)
            ?? data.InvoiceTemplates.FirstOrDefault(t => t.IsDefault);
        if (template != null)
            return template;

        var defaults = CreateDefaultTemplates();
        return defaults.FirstOrDefault(t => t.IsDefault) ?? defaults.First();
    }

    /// <summary>
    /// Creates the default set of invoice templates.
    /// </summary>
    public static List<InvoiceTemplate> CreateDefaultTemplates()
    {
        return
        [
            CreateProfessionalTemplate(),
            CreateModernTemplate(),
            CreateClassicTemplate(),
            CreateElegantTemplate(),
            CreateRibbonTemplate()
        ];
    }

    /// <summary>
    /// Creates the Professional template with default settings.
    /// </summary>
    public static InvoiceTemplate CreateProfessionalTemplate()
    {
        return new InvoiceTemplate
        {
            Id = "default-professional",
            Name = "Professional",
            BaseTemplate = InvoiceTemplateType.Professional,
            IsDefault = true,
            PrimaryColor = AppColors.PrimaryHover,
            SecondaryColor = AppColors.ChartGrid,
            AccentColor = AppColors.EmeraldHover,
            HeaderColor = AppColors.PrimaryHover,
            TextColor = AppColors.TextLight,
            BackgroundColor = AppColors.White,
            FontFamily = "Arial, Helvetica, sans-serif",
            HeaderText = "INVOICE",
            FooterText = "Thank you for your business!",
            ShowLogo = true,
            ShowCompanyAddress = true,
            ShowTaxBreakdown = true,
            ShowItemDescriptions = true,
            ShowPaymentInstructions = true,
            ShowDueDateProminent = true
        };
    }

    /// <summary>
    /// Creates the Modern template with default settings.
    /// </summary>
    public static InvoiceTemplate CreateModernTemplate()
    {
        return new InvoiceTemplate
        {
            Id = "default-modern",
            Name = "Modern",
            BaseTemplate = InvoiceTemplateType.Modern,
            IsDefault = false,
            PrimaryColor = AppColors.SlateDark,
            SecondaryColor = AppColors.SlateLight,
            AccentColor = AppColors.SkyBlue,
            HeaderColor = AppColors.SlateDark,
            TextColor = AppColors.SlateDark,
            BackgroundColor = AppColors.White,
            FontFamily = "'Segoe UI', Roboto, 'Helvetica Neue', Arial, sans-serif",
            HeaderText = "Invoice",
            FooterText = "Thank you for your business.",
            ShowLogo = true,
            ShowCompanyAddress = true,
            ShowTaxBreakdown = true,
            ShowItemDescriptions = true,
            ShowPaymentInstructions = true,
            ShowDueDateProminent = false
        };
    }

    /// <summary>
    /// Creates the Classic template with default settings.
    /// </summary>
    public static InvoiceTemplate CreateClassicTemplate()
    {
        return new InvoiceTemplate
        {
            Id = "default-classic",
            Name = "Classic",
            BaseTemplate = InvoiceTemplateType.Classic,
            IsDefault = false,
            PrimaryColor = AppColors.PrimaryDarkBg,
            SecondaryColor = AppColors.GrayBorder,
            AccentColor = AppColors.EmeraldDark,
            HeaderColor = AppColors.PrimaryDarkBg,
            TextColor = AppColors.TextLightAlt,
            BackgroundColor = AppColors.White,
            FontFamily = "Georgia, 'Times New Roman', Times, serif",
            HeaderText = "INVOICE",
            FooterText = "Thank you for your business!",
            ShowLogo = true,
            ShowCompanyAddress = true,
            ShowTaxBreakdown = true,
            ShowItemDescriptions = true,
            ShowPaymentInstructions = true,
            ShowDueDateProminent = false
        };
    }

    /// <summary>
    /// Creates the Elegant template with default settings.
    /// </summary>
    public static InvoiceTemplate CreateElegantTemplate()
    {
        return new InvoiceTemplate
        {
            Id = "default-elegant",
            Name = "Elegant",
            BaseTemplate = InvoiceTemplateType.Elegant,
            IsDefault = false,
            PrimaryColor = AppColors.IndigoText,
            SecondaryColor = AppColors.GrayLightest,
            AccentColor = AppColors.TealHover,
            HeaderColor = AppColors.IndigoText,
            TextColor = AppColors.TextLight,
            BackgroundColor = AppColors.White,
            FontFamily = "Georgia, 'Times New Roman', Times, serif",
            HeaderText = "Invoice",
            FooterText = "Thank you for your business!",
            ShowLogo = true,
            ShowCompanyAddress = true,
            ShowTaxBreakdown = true,
            ShowItemDescriptions = true,
            ShowPaymentInstructions = true,
            ShowDueDateProminent = true
        };
    }

    /// <summary>
    /// Creates the Ribbon template with default settings.
    /// </summary>
    public static InvoiceTemplate CreateRibbonTemplate()
    {
        return new InvoiceTemplate
        {
            Id = "default-ribbon",
            Name = "Ribbon",
            BaseTemplate = InvoiceTemplateType.Ribbon,
            IsDefault = false,
            PrimaryColor = AppColors.LightBlue,
            SecondaryColor = AppColors.YellowBright,
            AccentColor = AppColors.LightGreen,
            HeaderColor = AppColors.NavyBlue,
            TextColor = AppColors.DarkGrayText,
            BackgroundColor = AppColors.White,
            FontFamily = "'Open Sans', 'Segoe UI', Arial, sans-serif",
            HeaderText = "SALES RECEIPT",
            FooterText = "Thank you for your business!",
            ShowLogo = true,
            ShowCompanyAddress = true,
            ShowTaxBreakdown = true,
            ShowItemDescriptions = true,
            ShowPaymentInstructions = true,
            ShowDueDateProminent = false
        };
    }
}
