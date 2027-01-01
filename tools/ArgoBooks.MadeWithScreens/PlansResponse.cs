namespace ArgoBooks.MadeWithScreens;

/// <summary>What the website's plans address answers a visitor in Canada once config/plans.json lists the line among Premium's benefits.</summary>
internal static class PlansResponse
{
    public const string PremiumBenefit = "No “Made with Argo Books” line";

    public const string Json = """
        {
            "plans": {
                "free": {
                    "features": [
                        {"label": "Track every product, customer and sale"},
                        {"label": "See your numbers update in real time"},
                        {"label": "Keep every receipt in one place"},
                        {"label": "Send 25 invoices a month"},
                        {"label": "Take card payments on any invoice"},
                        {"label": "Scan 10 receipts a month, no typing"},
                        {"label": "Import 10 spreadsheets a month"},
                        {"label": "Import 5 bank statements a month"}
                    ]
                },
                "premium": {
                    "features": [
                        {"label": "Unlimited invoices"},
                        {"label": "Scan 500 receipts a month, no typing"},
                        {"label": "Import 500 spreadsheets a month"},
                        {"label": "Import 500 bank statements a month"},
                        {"label": "Connect your store and apps to the API"},
                        {"label": "Forecast revenue and spot trends early"},
                        {"label": "Sign in with your fingerprint or face"},
                        {"label": "No “Made with Argo Books” line"},
                        {"label": "Priority support when you need it"}
                    ]
                },
                "premium_payroll": {
                    "features": [
                        {"label": "Payroll built for your country's tax rules"},
                        {"label": "Any number of employees, no per-head fees"},
                        {"label": "Pay stubs and remittances worked out"},
                        {"label": "Year-end slips and tax forms ready to file"},
                        {"label": "Wages recorded in your books for you"}
                    ]
                }
            },
            "limits": {
                "free_invoice_monthly_limit": 25,
                "free_receipt_scan_monthly_limit": 10
            },
            "pricing": {
                "currency": "CAD",
                "premium_monthly_price": 15.0,
                "premium_yearly_price": 150.0,
                "premium_yearly_savings": 30.0,
                "premium_price_display": "$15 CAD",
                "premium_yearly_price_display": "$150 CAD",
                "premium_yearly_savings_display": "$30",
                "premium_payroll_monthly_price": 30.0,
                "premium_payroll_yearly_price": 300.0,
                "premium_payroll_yearly_savings": 60.0,
                "premium_payroll_yearly_price_display": "$300 CAD",
                "yearly_savings_up_to_display": "$60"
            }
        }
        """;
}
