# RAG evaluation

`ai-service/evaluation` measures search and answers with known questions. The sample set has 18 invented documents, 20 questions with a known source, and 7 questions that the documents do not answer.

## Run it

From `ai-service`, with Python packages installed, Qdrant running and the settings in `.env` or the environment:

```powershell
python -m evaluation.run --search-only            # Search only: no language model
python -m evaluation.run                          # Search and answers
python -m evaluation.run --judge-model MODEL_NAME # Also let a model grade the answers
python -m evaluation.run --dataset my-set.json    # Your own documents and questions
```

It writes `report.md` and `report.json` to `evaluation-results`, and uses a temporary Qdrant collection that it removes afterwards. A full run makes about four language model calls per question, plus one with a judge.

The sample set checks that the system works. To judge your own system, make a set with approved company documents and 50 or more real questions.

## What the scores mean

| Score | Kind | Meaning |
|---|---|---|
| Precision@K | Measured | Share of the first K documents that are expected ones. With one expected document, precision@5 cannot exceed 0.2, so the report also shows the best possible value. |
| Recall@K | Measured | Share of the expected documents in the first K |
| Mean reciprocal rank | Measured | 1 if the first expected document is always in first place, 0.5 for second place |
| Citation correctness | Measured | Share of cited documents that are expected ones |
| Fact coverage | Measured | Share of the expected facts that appear in the answer |
| Abstention | Measured | Whether it answers when it can, and gives no answer when the documents have none |
| Faithfulness | Estimated | Share of statements that the judge model finds supported by the sources |
| Answer relevance | Estimated | How well the judge model finds that the answer fits the question |

A model's opinion is never listed as measured. Scores that could not be produced are reported as "not measured", not as 0.

## Results so far

**Search, measured on 2026-12-26** with the local embedding model `bge-small-en-v1.5` and a real Qdrant server:

| Metric | Value | Best possible |
|---|---|---|
| Mean reciprocal rank | 0.904 | 1 |
| Recall@1 | 0.800 | 0.950 |
| Recall@3 | 0.950 | 1 |
| Recall@5 | 1.000 | 1 |
| Precision@1 | 0.850 | 1 |
| Precision@3 | 0.350 | 0.367 |
| Precision@5 | 0.220 | 0.220 |

These numbers apply to the default local model, not to OpenAI. The set is small and its documents are short, so real documents will be harder.

**Not measured yet:** answer relevance, faithfulness, citation correctness and abstention on this data set, and search with OpenAI embeddings. A full run needs more requests than Groq's free plan gives in a day.
