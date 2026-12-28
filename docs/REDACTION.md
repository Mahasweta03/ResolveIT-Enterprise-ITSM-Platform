# Work notes and redaction

Tickets, work notes, questions and searches are redacted before they are sent to the language model (Groq or OpenAI). Uploaded documents are not, so do not approve documents that contain secrets.

- **Removed:** passwords, API keys, access tokens, connection secrets, private keys, random-looking strings, email addresses, phone, card and identity numbers, and the full names of all users.
- **Checked again:** if something sensitive is still found, or the text cannot be checked, it is withheld. Work notes are also withheld when they seem to mention a credential in an unknown form.
- **Not guaranteed:** patterns cannot find everything. "He said it was bluehorse" looks like normal text. Names of people without an account are not recognized either.
- **Settings:** `Redaction:RedactNames`, `Redaction:RedactIpAddresses`, and `Redaction:CustomPatterns` (a list of `Name` and `Pattern`). The API does not start with an invalid pattern. New rules cause all tickets to be indexed again.

## Path of a work note

1. **Permission.** The user must be staff and allowed to open the incident. SQL Server decides. Employees can never use notes.
2. **Feature.** `Redaction:WorkNoteFeatures` must contain `Investigation`, or `Ask` for the assistant. In the assistant, the user must also ask for notes.
3. **Redaction.** Known patterns are replaced, for example with `[password removed]`.
4. **Second check.** The result is checked as if it were new text. If anything is found, or the check takes too long, the note is withheld and the user sees how many were.
5. **Audit.** An entry with the kinds and numbers of removed values is saved. If that fails, nothing is sent.
6. **Use.** Only the redacted text goes to the language model. Notes are never stored in Qdrant.

The code is in `src/ResolveIT.Infrastructure/Protection`. To turn work notes off for AI, set `Redaction:WorkNoteFeatures` to an empty list.
