# Known limitations

## Not tested

- **Real answers, beyond a small check.** On 2026-12-28, nine questions about four short sample documents were answered or refused correctly with Groq. Investigations and AI summaries were not tried with a real model, and OpenAI was not tried at all.
- **Load.** Nothing is known about many users or large numbers of documents.
- **Security from outside.** There was no penetration test and no scan of dependencies.
- **Other computers.** The deployment ran on one Windows PC with Docker Desktop, without HTTPS in front.

## AI

- Redaction finds patterns, not everything. See [REDACTION.md](REDACTION.md).
- Uploaded documents are not redacted. The sections that match a question go to the language model, so check documents before you approve them. With `EMBEDDING_PROVIDER=openai`, complete documents go to OpenAI already on upload.
- Groq's free plan has daily and per-minute limits for the whole installation, not per user. Long questions wait, and a request with too much text leaves out the weakest search results.
- The local search model is for English.
- Scanned PDFs have no text and are rejected. There is no text recognition.
- `SimilarIncidents:MinimumSimilarity` is 0.7 in Docker, chosen with 14 short example tickets for the local model. Check it with real tickets. OpenAI embeddings need a lower value.
- An approved document can be found after a few seconds, not at once.

## Permissions

- Problems have no team, so every manager sees all of them.
- An engineer who is assigned an incident of another team can open it, with its work notes.
- Administrators can read everything except the conversations of others.

## Operation

- Run one instance of the API only.
- The API uses the `sa` account in Docker Compose. Use a login with fewer rights in production.
- The keys for password links are stored unencrypted in the `api-keys` volume.
- Audit history, metrics and old conversations are not deleted automatically.
- Without [email](DOCKER.md#email), users cannot reset a forgotten password. New users then need a temporary password from an administrator.
- Some credentials are in the Git history and must be replaced. See [SECRET_ROTATION.md](SECRET_ROTATION.md).
- `GET /WeatherForecast` is left over from the project template. It returns random sample data to signed-in users.
