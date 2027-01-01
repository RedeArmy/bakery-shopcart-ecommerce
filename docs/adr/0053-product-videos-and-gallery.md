# ADR-0053: Product videos and the gallery of the product page

- **Status:** Accepted
- **Date:** 2027-01-01

## Context

The product page showed only the main photo. The shop wants a gallery like those of large online stores: several photos and videos, a magnifier and a full-screen viewer.

## Decision

- A product keeps up to five photos and two videos. Both live in `ProductImages`, told apart by `Kind`; only a photo can be the main picture.
- A video is MP4 or WebM, told apart by its first bytes, up to 20 MB. The server does not transcode it. The browser takes its still image from the first second and uploads both.
- `/api/v1/catalogue/videos/{key}` honours the `Range` header. From a bucket it downloads only from the requested position.
- The page shows thumbnails that change the picture on hover, arrows and swiping, a lens with an enlarged view beside the photo for a mouse, and a full-screen viewer with one tab for photos and another for videos.
- The gallery is written in the project, without a carousel library, so that it follows the Content Security Policy. The policy gains `media-src 'self' blob:`.

## Consequences

- A video reaches the customer as it was recorded: a codec the customer's browser cannot play shows nothing, and there are no lower qualities for slow connections.
- Videos are the heaviest traffic of the shop and go through the API; a CDN in front is the next step (FD-07).
- The edge accepts bodies of 23 MB only on the upload route of videos.
- The videos have no captions.

## Alternatives considered

- A hosted video service (YouTube, Vimeo, Cloudinary): less traffic and several qualities, but third parties in the page and another account to manage.
- Transcoding in the API: a large native dependency in a small container.
- A gallery library: more code shipped, and several set inline styles that the policy blocks.
