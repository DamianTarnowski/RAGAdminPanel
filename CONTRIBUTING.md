# Contributing to RAG Admin Panel

[Overview](README.md) · [Polski](README.pl.md) · [Set up the panel (PL)](docs/START.md) · [Run the tests (PL)](docs/TESTS.md) · [Code of conduct](#code-of-conduct)

## Try a change without a database

An easy place to start is a passage boundary. Open the sample, select a passage and check that the source highlights the exact same characters. A combining accent, emoji or Windows line ending makes a useful test case.

Use Git and the .NET 11 SDK. To reproduce the examples in this branch, start with the following checkout or download a ZIP of this revision. Run the remaining commands from the repository root.

`git clone --branch codex/portfolio https://github.com/DamianTarnowski/RAGAdminPanel.git`

`cd RAGAdminPanel`

`dotnet run --project tools/FragmentLab --launch-profile demo`

[Open the English sample](http://localhost:51842/?lang=en) · [Otwórz polski przykład](http://localhost:51842/?lang=pl)

Change the passage length or overlap, then export the ranges. Each range includes its start and excludes its end. Offsets count UTF-16 code units in the input text. To reconstruct the input, omit the overlap at the start of each subsequent passage. Stop the local demo with Ctrl+C before moving on.

## Choose a check

For a clean build, run these two commands.

`dotnet restore RAGAdminPanel.sln --locked-mode`

`dotnet build RAGAdminPanel.sln -c Release --no-restore -warnaserror`

This selection runs without a PostgreSQL server, graph or chat provider.

`dotnet test tests/RAGAdminPanel.Tests -c Release --no-build --filter "Category!=Live&Category!=LegacyProvider&Category!=Neo4j&Category!=PostgreSQL"`

| If you change | Start with |
| --- | --- |
| Passage boundaries or highlighting | [Splitter](src/RAGAdminPanel.Fragments/PassageSplitter.cs) and [browser reconstruction](tests/browser/passages.cjs) |
| Document filters, storage or ranking | [PostgreSQL tests](tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) and [panel walkthrough](tests/browser/panel.cjs) |
| Graph import or identity | [Graph guide (PL)](docs/GRAPH.md) and [Neo4j tests](tests/RAGAdminPanel.Tests/GraphIndexTests.cs) |
| Retrieval metrics | [What the measurements mean (PL)](docs/RETRIEVAL.md) and the standard-library Python tests |

For the metrics, run `python -B -m unittest discover -s eval -p "test_*.py"`.

The full panel uses PostgreSQL with the `vector` and `uuid-ossp` extensions. It stores documents on the server. Use a disposable test database and synthetic documents. Neo4j is optional. The browser-only example above runs independently of both services.

Keep real provider checks separate. They require explicit configuration and may incur costs. Report any cases you excluded or could not run. The [test guide (PL)](docs/TESTS.md) lists the prerequisites, isolation rules and commands for each suite.

## Prepare a contribution

1. Open an issue describing the behavior or feature. Include a small, reproducible example, expected and actual output, the commit, OS and SDK version. For a feature request, explain the use case and alternatives. Omit private documents, credentials, database strings and model transcripts containing personal data.
2. Fork the repository and create a focused branch. Use `feature/`, `bugfix/` or `hotfix/` as appropriate. Start general changes from the upstream default branch, `master`, and target `master`. For a fix that depends on this preview, start from the upstream `codex/portfolio` revision and select that same upstream branch as the pull request base. If the preview is missing from your fork, use the checkout above to create a topic branch and push that topic branch to your fork. Check the file list before submitting.
3. Follow the surrounding C# conventions. Use PascalCase for types and public members, camelCase for parameters and locals, and `_camelCase` for private fields. Keep asynchronous paths cancellable. Explain non-obvious decisions in comments.
4. Add a regression test that demonstrates the change. The project requires at least 80% coverage for new code and 95% for critical paths. Cover public service methods, boundary cases, errors and affected API and database operations. Include measured coverage when available and distinguish it from the test count.
5. Update the English and Polish introductions if a feature, dependency, option or setup step changes. Document public APIs with XML comments and examples. Include request and response fields, errors and realistic sample data for endpoint changes. Update the relevant [current guide (PL)](docs/README.md) for architectural changes.
6. Review the diff, run the applicable checks and submit the pull request. Use the existing `type(scope)` convention, for example `fix(search): preserve the selected source range`. Include the issue, scope, breaking changes, steps to reproduce, commands, results and any skipped cases. For interface changes include screenshots with synthetic data.

Maintainers review and test the change before approving a squash merge. Include local test results directly in the pull request. The project runs its checks outside GitHub Actions.

## Community

Bug reports, translations, documentation, tests, design work and code reviews all help. Check existing issues and [current documentation (PL)](docs/README.md) before opening a question. Regular contributors may be invited to help with issue triage, reviews, project direction and mentoring.

## Code of Conduct

This project and everyone participating in it is governed by our Code of Conduct. By participating, you are expected to uphold this code.

### Our pledge

We pledge to make participation in our project a harassment-free experience for everyone, regardless of age, body size, disability, ethnicity, gender identity and expression, level of experience, nationality, personal appearance, race, religion, or sexual identity and orientation.

### Expected behavior

- Use welcoming and inclusive language
- Be respectful of differing viewpoints and experiences
- Gracefully accept constructive criticism
- Focus on what is best for the community
- Show empathy towards other community members

[Project license](LICENSE) · [Earlier contribution guide](https://github.com/DamianTarnowski/RAGAdminPanel/blob/d2a911f9b241a796dd2b5e702abf90129d4522f4/CONTRIBUTING.md)
