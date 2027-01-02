# ADR-0054: Personal data and the acceptance of the terms

<!-- cspell:words Decreto DIACO -->

- **Status:** Accepted
- **Date:** 2027-01-01

## Context

The shop published no terms or policies, kept every account forever and gave a person no way to get a copy of their data or to be forgotten (TD-44, TD-49, open question 14). The consumer law of Guatemala (Decreto 06-2003) sets duties on written conditions and withdrawal. We found no general data protection law in force.

## Decision

- Registering and confirming an order carry the version of the terms. The API refuses any other than the current one and records which was accepted, when and for which order. The application account can add and read these rows, not change them.
- The texts are pages of the web application, one version at a time; the version is written in the API and in the web application, and a test compares them.
- A registered customer downloads the profile, addresses and orders, and erases the account with the password. Erasing replaces name, email, phone and addresses and closes every session; the row and the orders stay, as the record of the sale. It is refused while an order or a refund is open.
- Guest accounts older than thirty days with no order, no standing or recent reservation, no live session and no recently used cart are deleted.
- The application account changes the contact data of registered customers only through `VW_Customer_Erasure`, which excludes staff and guests. A view cannot compare the old value with the new one, so the guard trigger `TR_Users_ContactGuard` lets that account write only the erased form. Like the triggers of the append-only tables, it protects data and decides nothing of the business (ADR-0032).

## Consequences

- Someone who takes over the application account could erase customers, which is destructive but gives them no account; it cannot redirect an email address.
- Orders, payment proofs and the audit log keep what they recorded. How long they must be kept is for an accountant to confirm.
- An erased customer can no longer look an order up with their email.
- Earlier accounts and orders have no recorded acceptance.
- The texts are drafts: they need the business data, and review by someone who knows the consumer law, including whether the terms must be registered with DIACO.

## Alternatives considered

- Deleting the account row: orders reference it, and they must be kept.
- Accepting the terms by continuing to use the site: it leaves no evidence of which text a person saw.
- A consent banner for cookies: the browser keeps only what the session and the cart need.
