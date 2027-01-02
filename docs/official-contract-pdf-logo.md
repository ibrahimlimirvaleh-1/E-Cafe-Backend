# Official contract PDF logo refresh

The authenticated file view and download routes still use the linked contract
file ID and read the stored bytes. They revalidate that attachment and the
restaurant permission after storage read. The response is private and
non-cacheable as before; no new route, storage object, database field or write
is involved.

Only the known 512-pixel legacy cup artwork in a recognized ECafe A4 header
is replaced. The matcher checks the original image fingerprint and its actual
PDF draw position on every page before replacing any resource. It does not use
current contract terms or rebuild the PDF body. Already branded, unknown and
out-of-bounds layouts do not get a logo change. Signed and encrypted documents
are not rewritten. Bounded, optional logo inspection failure does not remove
the existing owner stamp for otherwise eligible unsigned documents.

The owner stamp is still applied only if the stored current file is the one
bound to an actual owner approval. Its original recorded date and contract
number are used. The original file, file link, historical amounts and dates,
approval, audit records and status remain unchanged.

Test fixtures in `tests/ECafe.Tests/Fixtures/ContractDocuments` are synthetic
one- and two-page contract previews from the previous logo and pagination tests.
They include the two historical header sizes and an approved preview with its
existing visible stamp. They are not production documents.
