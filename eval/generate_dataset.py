#!/usr/bin/env python3
"""Build a reproducible known-title probe from a document export."""

import argparse
import json
from pathlib import Path
from uuid import UUID


def questions(corpus, limit):
    if not 1 <= limit <= 2000:
        raise ValueError("Wybierz od 1 do 2000 różnych tytułów.")
    documents = {}
    for number, line in enumerate(corpus, 1):
        if not line.strip():
            continue
        try:
            row = json.loads(line)
            identity = UUID(str(row["id"]))
            title = row["title"].strip()
            if not identity.int or not title or len(title) > 2000:
                raise ValueError()
        except (ValueError, KeyError, TypeError, AttributeError) as error:
            raise ValueError(f"Wiersz {number} wymaga identyfikatora UUID i tytułu.") from error
        if identity in documents and documents[identity] != title:
            raise ValueError(f"Sprzeczne tytuły tego samego dokumentu w wierszu {number}.")
        documents[identity] = title
    if not documents:
        raise ValueError("Brak dokumentów.")
    grouped = {}
    for identity, title in documents.items():
        grouped.setdefault(title.lower(), []).append(str(identity))
    return [
        {"query": title, "expected_document_ids": sorted(grouped[title])}
        for title in sorted(grouped)[:limit]
    ]


def main():
    parser = argparse.ArgumentParser(description="Tworzy pytania z tytułów i grupuje dokumenty o tej samej nazwie.")
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--size", type=int, default=200)
    args = parser.parse_args()
    try:
        if args.corpus.resolve() == args.out.resolve():
            raise ValueError("Wybierz osobny plik wynikowy.")
        with args.corpus.open(encoding="utf-8-sig") as corpus:
            rows = questions(corpus, args.size)
        with args.out.open("w", encoding="utf-8", newline="\n") as output:
            for row in rows:
                output.write(json.dumps(row, ensure_ascii=False) + "\n")
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
