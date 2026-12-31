# ADR-0018: Storage of payment proofs

- **Status:** Accepted
- **Date:** 2026-10-28

## Context

Customers upload images or PDFs as proof of deposit. These files are sensitive, untrusted and must not be reused to defraud.

## Decision

Files are stored in a private named volume (local disk now, object storage later) outside any static directory, under an opaque UUID key. Metadata, MIME type, size and SHA-256 are stored in `PaymentProofs`. The type is validated by magic bytes (JPEG, PNG, PDF), not by extension or client header; the size limit is 5 MB. Download is only through the authenticated API, for the owner or an operator, with `nosniff`, `Cache-Control: private, no-store` and `Content-Security-Policy: sandbox`. The .NET backend stores and serves the files (`IProofStore`, on this volume or in a bucket: [ADR-0046](0046-payment-proofs-in-s3-compatible-storage.md)); the sweep below runs there too (`OrphanProofSweep`). If the database refuses the proof, the service removes the file; after any other failure it keeps it, since the write may have been committed. A job (with the period of the purge) deletes the files that stayed behind when the service stopped between saving and registering: only names with the form of a storage key, older than one day and without a `PaymentProofs` row. More than 25 of them at once mean that the database does not match the volume (a restore from an older copy, a wrong database), so the job deletes nothing and logs an error.

## Consequences

- A proof cannot be reused in another payment (unique bank reference and file hash).
- A human decides whether the content is genuine.
- `CSP: sandbox` protects a response that a browser opens as a page. The panel downloads the file and shows it from a local `blob:` address, which does not carry that header; there the protection is the type, taken from the first bytes.

## Ownership of the volume

The files belong to the user of the .NET image (1654) with mode `0600`. The one-shot service `proofs-init` gives the volume to that user before the .NET backend starts, which also adopts the files that Express stored. The volume directory is `0700`: only that user reaches it, and Express does not mount it.

## Alternatives considered

- Public bucket or static folder: exposes personal financial documents.

## Links

- [Design v3 §12.7 and D25](../design/source/DISENO_SHOPCART_v3.md)
