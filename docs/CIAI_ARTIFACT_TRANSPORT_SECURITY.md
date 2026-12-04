<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# CiAi Artifact Transport Security

## 01 — What

Execution's artifact retrieval transport is a host-owned security boundary. A validated notice supplies one immutable HTTPS URI, but URI validation alone is not sufficient to prevent server-side request forgery (SSRF): DNS can resolve a permitted hostname to a private address, and DNS answers can change between validation and connection.

`PinnedHttpsArtifactHttpClientFactory` creates a direct `HttpClient` for one registered HTTPS origin. Its connection callback resolves the hostname at connection time, rejects the complete DNS answer set if any address is not publicly routable, and connects to a vetted IP address. The HTTP request retains the original hostname for TLS certificate validation and SNI.

`PinnedHttpsCiAiArtifactTransport` creates one independently pinned client per explicitly registered origin. It sends the already-validated retrieval URI unchanged, disables automatic redirects, proxies, cookies, and automatic decompression, and returns response metadata to the retrieval coordinator. It does not attach or forward credentials.

## 02 — Why

The transport must defend against:

- loopback, private, link-local, carrier-grade NAT, documentation, multicast, reserved, and other special-purpose IP ranges;
- DNS rebinding between a preflight lookup and the actual socket connection;
- redirects to a different host or address;
- ambient proxy configuration that could route around direct connection policy;
- cleartext HTTP, non-standard ports, embedded credentials, and query-string tokens.

The host must still compare the requested URI's scheme, host, port, and origin against the exact trusted provider registration. The transport binds connections to registered DNS hostnames; it does not decide which provider is trusted.

## 03 — How

1. Register each provider origin as a credential-free `https://hostname/` URI on port 443.
2. Create the transport with `PinnedHttpsCiAiArtifactTransport.Create(registeredOrigins)`.
3. Send only the exact retrieval URI already validated against one registered origin; do not construct a new URI from callback fields.
4. Keep automatic redirects disabled. The retrieval coordinator rejects any 3xx response or changed final URI; never follow a redirect manually.
5. Require HTTP 200 and the expected `application/json` response media type.
6. Stream no more than the notice's declared size plus one byte. The current v1 artifact limit is **1 MiB**, with a bounded retrieval timeout.
7. Pass the exact bytes to `CiAiArtifactContentVerifier.Verify`; do not parse or consume the report before digest, size, and expiry verification.

The factory's `ConnectCallback` resolves DNS for each new connection and validates the complete returned address set immediately before connecting. It pins the socket to a vetted address while preserving the original hostname for TLS. The address classifier is deliberately conservative: it rejects special-purpose IPv4 ranges and admits only an appropriately filtered IPv6 global-unicast subset. This is an application policy, not a replacement for network egress controls. Production deployment should additionally enforce outbound firewall rules and provider-origin allowlists.

## 04 — See it in a minute

The contract tests cover public IPv4/IPv6 examples, private and special-purpose address rejection, strict HTTPS-origin validation, and client construction. Retrieval coordinator tests cover redirect/final-URI rejection, HTTP status and media type, bounded reads, expiry, exact size, and SHA-256 verification. They do not perform live DNS, socket, TLS, provider authentication, or external artifact retrieval tests.

## 05 — Choose your next step

- Run deployment-level egress and DNS-rebinding tests against a controlled provider endpoint.
- Add a production callback host and authentication adapter using the approved host identity provider; credentials must remain outside prompts and Execution domain state.
- Verify provider-origin allowlists and outbound firewall rules in the deployment environment.

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="320" /></p>
