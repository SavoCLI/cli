# Security Audit

Review C# code for the following, in order:

1. **Injection** — SQL/command/path constructed by string concatenation with
   user input. Require parameterised queries and arguments.
2. **Authentication & authorisation** — endpoints missing `[Authorize]`,
   checks done only in the UI, IDOR (object ids taken from the request without
   an ownership check).
3. **Secrets** — connection strings, keys or tokens in source, config committed
   to git, or logged. Require environment/secret-store usage.
4. **Deserialisation** — untrusted input fed to unsafe serializers
   (e.g. `BinaryFormatter`, unrestricted `JsonSerializer` with type handling).
5. **Cryptography** — homegrown crypto, MD5/SHA1 for security purposes,
   ECB mode, hard-coded IVs.
6. **Error leakage** — stack traces or internal details returned to clients.

For each finding: state the file and line, why it is exploitable, and the
smallest correct fix. Do not speculate about risk without showing the data flow.
