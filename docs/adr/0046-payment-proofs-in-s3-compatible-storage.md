# ADR-0046: Payment proofs can live in S3-compatible storage

- **Status:** Accepted
- **Date:** 2026-12-30
- **Extends:** [ADR-0018](0018-storage-of-payment-proofs.md)

## Context

[ADR-0018](0018-storage-of-payment-proofs.md) keeps the proofs in a private volume, "object storage later". The first tests in production run the API on a container platform that scales to zero and gives no durable disk: a proof written there is lost when the instance stops, while its row stays in the database.

## Decision

The backend reads and writes proofs through one interface, `IProofStore`, with two implementations: the private volume, which stays the default, and a bucket reached through the S3 protocol. The bucket is used when the five `PAYMENT_PROOFS_S3_*` settings are present ([reference](../operations/configuration-reference.md)). With only some of them, or with an `http` address outside the machine itself, the host does not start.

- The storage is Supabase Storage through its S3 endpoint. The S3 protocol was chosen over the Supabase API because its keys reach only the files, not the rest of the project, and because it is not tied to one provider.
- Nothing changes in who may read a proof: the download still goes through the authenticated API with the same headers. No presigned or public address of the storage is ever given out.
- The storage key is the same server-generated UUID. Objects are written without a declared type; the type served comes from the database.
- The bucket must be private and belong to one environment. The sweep of orphan proofs removes what its own database does not record, so two environments sharing a bucket would remove each other's files (it stops only above 25 at once).

## Consequences

- The API can run on a platform without a durable disk and with more than one instance.
- The keys of the storage give full access to every bucket of the project, so the project holds nothing but the proofs, and the keys are secrets of the deployment.
- Financial documents are held by a third party. Encryption at rest, location and retention are those of the provider.
- The provider's free plan takes no backups of the files.
- A wrong bucket or key is noticed at the first upload, not at start-up: readiness does not probe the storage.
- The tests run against a stand-in that checks neither keys nor signatures. A new provider needs a manual upload, download and removal before it is trusted.
- Existing files are not moved: a deployment that changes store must copy them, keeping each name, before it switches.

## Alternatives considered

- Supabase Storage API with the service key: the key would reach the whole project.
- Presigned addresses: the browser would fetch from the provider, outside the headers and the policy of the API.
- Signing the S3 requests by hand: avoids a dependency and adds security code to maintain.
- The file in the database: it grows the database, whose free offer is the tighter limit, and every backup with it.

## Links

- [ADR-0018](0018-storage-of-payment-proofs.md)
