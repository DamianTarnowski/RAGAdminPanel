# RAG Admin Panel

**English** · [Polski](README.pl.md) · [Local setup (PL)](docs/START.md) · [Tests (PL)](docs/TESTS.md)

Trace a search result back to its exact place in a document. The application stores source ranges alongside vectors, combines keyword and vector results, and measures retrieval against expected documents.

## Try the splitter without a server account

**[Explore the river notes](https://app.aidamian.uk/portfolio/#en/passages)**. Change the overlap and read the range of the second passage. The example uses ten recorded splits per language.

To split your own text, run the local tool. It uses the same C# code as the importer. With the .NET 11 SDK installed, start in the repository root.

`dotnet run --project tools/FragmentLab --launch-profile demo`

[Open the English demo on localhost:51842](http://localhost:51842/?lang=en) · [Source setup](CONTRIBUTING.md#try-a-change-without-a-database)

No database, model, key or cloud account is required for this tool. Once it loads, your text stays in the browser tab. Try a UTF-8 text or Markdown file, or start with the supplied field notes.

![An English passage selected in the document. Orange marks text carried forward and green marks new text.](docs/images/passages.png)

1. Select **Passage 2**. The sample range starts at 153 and ends just before 312. Its 159 UTF-16 units consist of 36 shared units and 123 new ones.
2. Switch between **Sentences** and **Fixed length**. Change the limit or overlap and watch the source selection move.
3. Choose **Download JSON**. Each passage carries its exact source text, offsets, actual overlap and the reason for the break.

To reconstruct the document, take each passage in order, omit its leading overlap and concatenate the rest. [The browser test](tests/browser/passages.cjs) does this for both languages, CRLF line endings and combined Unicode characters. See the [splitter](src/RAGAdminPanel.Fragments/PassageSplitter.cs) and its [boundary tests](tests/RAGAdminPanel.Tests/PassageBoundaryTests.cs).

## Check a retrieval score independently

A [recorded run](eval/examples/retrieval.json) contains document IDs for four queries against synthetic notes. It omits the query text. Three retrieved the expected document in first place. One was deliberately labeled with a different document. Recompute the result using Python 3 and the standard library.

`python eval/run_ragas.py --dataset eval/examples/retrieval.json --out scores.json`

Hit@5, MRR@10 and Recall@10 each equal **0.75** for this example. This checks how scores are calculated. It says nothing about accuracy on a different collection or the quality of generated answers. The script retains its historical filename and scores recorded rankings only.

[Inspect the measurement and its limits (PL)](docs/RETRIEVAL.md)

## Follow the same data through the application

| Step | Implementation |
| --- | --- |
| Read TXT, Markdown, HTML, DOCX and PDF | [Document processing](src/RAGAdminPanel/Services/DocumentProcessorService.cs) |
| Compare splits without writing to the index | [In-memory comparison](src/RAGAdminPanel/Services/DocumentComparison.cs) |
| Store a document and its passages together | [PostgreSQL store](src/RAGAdminPanel/Services/VectorStoreService.cs) |
| Filter searches by organization, bot, document type, date and title | [Shared document filters](src/RAGAdminPanel/Data/DocumentScope.cs) |
| Combine evidence from both searches | [Weighted and reciprocal rank fusion](src/RAGAdminPanel/Services/HybridRanking.cs) |
| Verify measured outcomes | [Database integration tests](tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) and [browser scenario](tests/browser/panel.cjs) |

The administration panel and the in-depth guides are in Polish. It uses Blazor Interactive Server, MudBlazor, EF Core and PostgreSQL with pgvector. The local ONNX encoder can index a note without a chat provider. The full panel stores content on the server. Use the standalone demo above for browser-only processing.

## See what was indexed

[The local server profile](docs/CONFIGURATION.md) needs an explicit PostgreSQL connection. Use the `demo` launch profile for local vectors and semantic ranking. The [optional Neo4j view](docs/GRAPH.md) reuses the saved passage IDs. In this example, the same 200 units of text appear in both passages of the river log.

[![Three documents, four passages and four links. Two green bars mark overlapping ranges in a river log.](docs/images/graph.png)](docs/GRAPH.md)

[Start the panel](docs/START.md) · [Read the architecture notes](docs/SOURCE_RANGES.md) · [Run the tests](docs/TESTS.md) · [Contributing](CONTRIBUTING.md)
