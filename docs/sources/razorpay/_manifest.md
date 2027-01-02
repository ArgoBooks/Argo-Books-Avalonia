# Manifest: Razorpay invoice payments for Indian businesses

The saved copies are in `C:\Users\evand\Desktop\Tax sources\Payment provider sources\Razorpay\`, not in git. Read `docs/sources/razorpay/` in the paths below as that folder, and copy this manifest there again when you change it.

Sources for taking invoice payments on the customer payment portal through a business's own Razorpay account: how Argo Books connects to that account (partner OAuth), how the portal takes a payment (Standard Checkout with an order), how the server learns about it (webhooks), and when the money reaches the business (settlement). Razorpay publishes a Markdown copy of every docs page, so each file here is that copy with the site's own index note at the top removed. All were read on 2026-12-31.

## Partners and OAuth

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-partners-about.txt | About Partners | https://razorpay.com/docs/partners/ | 2026-12-31 |
| razorpay-partners-become-a-partner.txt | Become a Razorpay Partner | https://razorpay.com/docs/partners/become-a-partner/ | 2026-12-31 |
| razorpay-partners-new-to-razorpay.txt | New to Razorpay | https://razorpay.com/docs/partners/new-to-razorpay/ | 2026-12-31 |
| razorpay-partners-faqs.txt | Frequently Asked Questions (FAQs) | https://razorpay.com/docs/partners/faqs/ | 2026-12-31 |
| razorpay-tp-about.txt | Technology Partners | https://razorpay.com/docs/partners/technology-partners/ | 2026-12-31 |
| razorpay-tp-become-technology-partner.txt | Become a Technology Partner | https://razorpay.com/docs/partners/technology-partners/become-technology-partner/ | 2026-12-31 |
| razorpay-tp-kyc.txt | Submit KYC Details | https://razorpay.com/docs/partners/technology-partners/kyc/ | 2026-12-31 |
| razorpay-tp-process-payments.txt | Process Payments | https://razorpay.com/docs/partners/technology-partners/process-payments/ | 2026-12-31 |
| razorpay-tp-embedded-payments.txt | Embedded Payments | https://razorpay.com/docs/partners/technology-partners/embedded-payments/ | 2026-12-31 |
| razorpay-oauth-about.txt | About OAuth | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/ | 2026-12-31 |
| razorpay-oauth-integration-steps.txt | Build Integration | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/integration-steps/ | 2026-12-31 |
| razorpay-oauth-sub-merchants.txt | OAuth for Sub-Merchants | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/integration-steps/sub-merchants/ | 2026-12-31 |
| razorpay-oauth-test-integration.txt | Test Integration | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/test-integration/ | 2026-12-31 |
| razorpay-oauth-go-live-checklist.txt | Go-live Checklist | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/go-live-checklist/ | 2026-12-31 |
| razorpay-oauth-errors.txt | Errors | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/errors/ | 2026-12-31 |
| razorpay-oauth-subscribe-to-webhooks.txt | Subscribe to Webhooks | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/subscribe-to-webhooks/ | 2026-12-31 |
| razorpay-oauth-revoke-access.txt | Revoke Access to Application | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/integrate-oauth/revoke-access/ | 2026-12-31 |
| razorpay-webhooks-partners-oauth.txt | Partners OAuth Webhook Events | https://razorpay.com/docs/webhooks/partners/oauth/ | 2026-12-31 |
| razorpay-oauth-status.txt | Onboarding Status | https://razorpay.com/docs/partners/technology-partners/onboard-businesses/status/ | 2026-12-31 |

## Checkout, orders and payment links

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-checkout-standard.txt | Web Standard Checkout Prerequisites | https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/ | 2026-12-31 |
| razorpay-checkout-standard-integration-steps.txt | Integration Steps | https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/integration-steps/ | 2026-12-31 |
| razorpay-checkout-standard-best-practices.txt | Best Practices for Standard Checkout Integration | https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/best-practices/ | 2026-12-31 |
| razorpay-checkout-configure-payment-methods.txt | About Payment Methods Configuration | https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/configure-payment-methods/ | 2026-12-31 |
| razorpay-checkout-supported-methods.txt | Supported Methods | https://razorpay.com/docs/payments/payment-gateway/web-integration/standard/configure-payment-methods/supported-methods/ | 2026-12-31 |
| razorpay-server-php-integration-steps.txt | Integration Steps | https://razorpay.com/docs/payments/server-integration/php/integration-steps/ | 2026-12-31 |
| razorpay-orders-about.txt | About Orders | https://razorpay.com/docs/payments/orders/ | 2026-12-31 |
| razorpay-orders-api-create.txt | Create an Order | https://razorpay.com/docs/api/orders/create/ | 2026-12-31 |
| razorpay-payment-links-about.txt | About Payment Links | https://razorpay.com/docs/payments/payment-links/ | 2026-12-31 |

## API keys

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-api-authentication.txt | API Authentication | https://razorpay.com/docs/api/authentication/ | 2026-12-31 |
| razorpay-api-keys.txt | API Keys | https://razorpay.com/docs/payments/dashboard/account-settings/api-keys/ | 2026-12-31 |

## Webhooks

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-webhooks-about.txt | About Webhooks | https://razorpay.com/docs/webhooks/ | 2026-12-31 |
| razorpay-webhooks-payments.txt | Payments Webhook Events | https://razorpay.com/docs/webhooks/payments/ | 2026-12-31 |
| razorpay-webhooks-validate-test.txt | Validate and Test Webhooks | https://razorpay.com/docs/webhooks/validate-test/ | 2026-12-31 |
| razorpay-webhooks-best-practices.txt | Best Practices | https://razorpay.com/docs/webhooks/best-practices/ | 2026-12-31 |

## Payments and refunds

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-payments-fetch-with-id.txt | Fetch a Payment With ID | https://razorpay.com/docs/api/payments/fetch-with-id/ | 2026-12-31 |
| razorpay-payments-entity.txt | Payments Entity | https://razorpay.com/docs/api/payments/entity/ | 2026-12-31 |
| razorpay-orders-fetch-payments.txt | Fetch Payments for an Order | https://razorpay.com/docs/api/orders/fetch-payments/ | 2026-12-31 |
| razorpay-refunds-about.txt | About Refunds | https://razorpay.com/docs/payments/refunds/ | 2026-12-31 |
| razorpay-refunds-about-api.txt | Refunds | https://razorpay.com/docs/api/refunds/ | 2026-12-31 |
| razorpay-refunds-create-normal.txt | Create a Normal Refund | https://razorpay.com/docs/api/refunds/create-normal/ | 2026-12-31 |
| razorpay-refunds-entity.txt | Refunds Entity | https://razorpay.com/docs/api/refunds/entity/ | 2026-12-31 |
| razorpay-refunds-fetch-specific.txt | Fetch a Specific Refund for a Payment | https://razorpay.com/docs/api/refunds/fetch-specific-refund-payment/ | 2026-12-31 |
| razorpay-webhooks-refunds.txt | Refunds Webhook Events | https://razorpay.com/docs/webhooks/refunds/ | 2026-12-31 |
| razorpay-api-errors.txt | About Errors | https://razorpay.com/docs/errors/ | 2026-12-31 |

## Settlement

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-settlements-about.txt | About Settlements | https://razorpay.com/docs/payments/settlements/ | 2026-12-31 |
| razorpay-settlements-faqs.txt | Frequently Asked Questions (FAQs) | https://razorpay.com/docs/payments/settlements/faqs/ | 2026-12-31 |

## Payment methods and testing

| File | Title | URL | Read |
|---|---|---|---|
| razorpay-upi-about.txt | About UPI | https://razorpay.com/docs/payments/payment-methods/upi/ | 2026-12-31 |
| razorpay-netbanking-about.txt | Netbanking | https://razorpay.com/docs/payments/payment-methods/netbanking/ | 2026-12-31 |
| razorpay-payment-methods-about.txt | About Payment Methods | https://razorpay.com/docs/payments/payment-methods/ | 2026-12-31 |
| razorpay-test-upi-details.txt | Test UPI ID Details | https://razorpay.com/docs/payments/payments/test-upi-details/ | 2026-12-31 |
| razorpay-test-card-details.txt | Test Cards Details to Test Payments and Subscriptions | https://razorpay.com/docs/payments/payments/test-card-details/ | 2026-12-31 |
| razorpay-account-activation-support.txt | Account Activation Support | https://razorpay.com/docs/payments/account-activation-support/ | 2026-12-31 |

## What the integration takes from each source

- Every partner starts as a Service Partner and asks to switch to Technology Partner from Partner, Home; Razorpay reviews the request in about 2 to 3 weeks, and full KYC follows for commissions: razorpay-tp-become-technology-partner.txt, razorpay-tp-kyc.txt.
- Partners can be based in any country but can only onboard businesses in the country they joined for: razorpay-partners-about.txt.
- Registering an OAuth application on the Dashboard needs the Technology Partner type; Technology Partners must use OAuth rather than ask businesses for their credentials: razorpay-oauth-about.txt.
- Each application gets a development client (test mode, any redirect address) and a production client (live mode, HTTPS redirect only): razorpay-oauth-integration-steps.txt, razorpay-oauth-test-integration.txt, razorpay-oauth-go-live-checklist.txt.
- The owner of the business's Razorpay account approves access at auth.razorpay.com/authorize with scope read_write and a state value the server checks; a refusal comes back as access_denied and an account not cleared for payments as merchant_rejected: razorpay-oauth-integration-steps.txt, razorpay-oauth-sub-merchants.txt, razorpay-oauth-errors.txt.
- The code is exchanged at auth.razorpay.com/token for an access token (90 days), a refresh token (180 days, replaced on each refresh), a public token for Checkout and the business's razorpay_account_id; tokens are revoked at auth.razorpay.com/revoke: razorpay-oauth-integration-steps.txt.
- With OAuth the server creates the order with the access token as a Bearer token, Checkout opens with the public token in place of key_id, and the payment signature is an HMAC SHA256 of order_id|razorpay_payment_id with the client secret: razorpay-oauth-integration-steps.txt, razorpay-tp-process-payments.txt.
- account.app.authorization_revoked tells the server a business has disconnected: razorpay-webhooks-partners-oauth.txt, razorpay-oauth-revoke-access.txt. Webhooks are set once per application and cover every connected business: razorpay-oauth-subscribe-to-webhooks.txt.
- An order is created first, amounts are in paise, and Checkout returns razorpay_payment_id, razorpay_order_id and razorpay_signature to the handler, which the server must verify before marking anything paid: razorpay-orders-about.txt, razorpay-orders-api-create.txt, razorpay-checkout-standard-integration-steps.txt.
- prefill.method can open Checkout on UPI, card or netbanking, but only when prefill.email and prefill.contact are also given, which is why the portal asks for both; a number without a country code is read as Indian (+91): razorpay-checkout-standard-integration-steps.txt.
- Webhooks are signed with X-Razorpay-Signature over the raw body, must answer 2XX within 5 seconds, are retried, and can arrive more than once: razorpay-webhooks-validate-test.txt, razorpay-webhooks-best-practices.txt, razorpay-webhooks-payments.txt (payment.captured, payment.failed, order.paid).
- UPI collect by typed UPI ID is being withdrawn from 28 February 2026 outside a few exemptions, so UPI on the portal is a QR code on a computer and the UPI app on a phone: razorpay-upi-about.txt.
- Netbanking sends the customer to their own bank's login and is on by default: razorpay-netbanking-about.txt.
- Payment links are the alternative to Checkout on the portal page; the portal keeps Checkout so the customer never leaves the invoice: razorpay-payment-links-about.txt.
- Before an invoice is marked paid the server fetches the payment with the access token and checks it is captured, belongs to the order it created, and is for the order's amount in rupees: razorpay-payments-fetch-with-id.txt, razorpay-payments-entity.txt, razorpay-orders-fetch-payments.txt.
- A refund is a POST to the payment's refund endpoint with the amount in paise; it starts as pending and refund.processed or refund.failed reports the result: razorpay-refunds-create-normal.txt, razorpay-refunds-entity.txt, razorpay-webhooks-refunds.txt, razorpay-refunds-about.txt.
- Failed API calls return an error object with code, description, source, step and reason: razorpay-api-errors.txt.
- Settlement is in rupees, net of Razorpay's fee and the GST on that fee, to the business's bank account on its own schedule, only once its KYC is approved: razorpay-settlements-about.txt, razorpay-settlements-faqs.txt.
- A business can generate a key id and secret itself, test keys at once and live keys only after its website is verified; it gets one key pair per account and Razorpay tells it never to share the secret: razorpay-api-keys.txt, razorpay-api-authentication.txt.
- Test mode payments use the test UPI IDs and test cards: razorpay-test-upi-details.txt, razorpay-test-card-details.txt.
