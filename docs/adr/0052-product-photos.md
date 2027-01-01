# ADR-0052: Product photos resized by the browser

- **Status:** Accepted
- **Date:** 2027-01-01
- **Amended by:** [ADR-0053](0053-product-videos-and-gallery.md): five photos per product, not eight

## Context

A product could not have a photo (TD-43). The API runs in a small container, and processing images there would need a native library.

## Decision

- The browser draws each photo at widths of 320, 800 and 1600 pixels, as WebP or, where it cannot, JPEG, and uploads the three with a description.
- The API accepts only JPEG and WebP, told apart by their first bytes, up to 1.5 MB each and eight photos per product.
- The files live in a volume or, with `PRODUCT_IMAGES_S3_*`, in an S3-compatible bucket, under a name the server generates. The database keeps the key.
- The API serves them without a session and with a cache of one year; a new upload gets a new key.

## Consequences

- The API trusts the sizes the browser sends: an administrator could upload another picture in one of them.
- Every first view of a photo goes through the API and uses its traffic; a CDN in front is the next step (FD-07).
- `--copy-proofs` does not copy the photos.
- The application account may now insert, update and delete in `ProductImages`.

## Alternatives considered

- Resizing in the API: a native dependency and memory spikes in a small container.
- A public bucket with direct addresses: ties the stored address to one provider and opens the bucket.
