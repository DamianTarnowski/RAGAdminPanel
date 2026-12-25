#!/usr/bin/env python3
"""Recompute retrieval metrics from recorded rankings. No answer-quality judge is run."""

import argparse
import json
from pathlib import Path
from uuid import UUID


def unique_ids(values):
    if not isinstance(values, list):
        raise ValueError()
    ids = list(dict.fromkeys(UUID(str(value)) for value in values))
    if any(not identifier.int for identifier in ids):
        raise ValueError()
    return ids


def score(rows):
    hits = 0
    reciprocal_sum = recall_sum = 0.0
    count = 0
    for number, row in enumerate(rows, 1):
        try:
            expected = set(unique_ids(row["expected_document_ids"]))
            observed = unique_ids(row["retrieved_document_ids"])[:10]
            if not expected:
                raise ValueError()
        except (KeyError, ValueError, TypeError, AttributeError) as error:
            raise ValueError(f"Wiersz {number} wymaga oczekiwanych i zwróconych identyfikatorów dokumentów.") from error
        position = next((i for i, item in enumerate(observed, 1) if item in expected), None)
        if position is not None:
            hits += int(position <= 5)
            reciprocal_sum += 1.0 / position
        recall_sum += len(expected.intersection(observed)) / len(expected)
        count += 1
    if not count:
        raise ValueError("Brak wyników do oceny.")
    return {
        "count": count,
        "hit@5": hits / count,
        "mrr@10": reciprocal_sum / count,
        "recall@10": recall_sum / count,
    }


def records(path):
    with path.open(encoding="utf-8-sig") as source:
        if path.suffix.lower() == ".json":
            report = json.load(source)
            if (not isinstance(report, dict) or report.get("protocol") != "retrieval-v1"
                    or not isinstance(report.get("cases"), list)
                    or len(report["cases"]) != report.get("count")):
                raise ValueError("Ten raport nie zawiera kompletnego zestawu wyników.")
            yield from report["cases"]
        else:
            for number, line in enumerate(source, 1):
                if not line.strip():
                    continue
                try:
                    yield json.loads(line)
                except json.JSONDecodeError as error:
                    raise ValueError(f"Nieprawidłowy JSON w wierszu {number}.") from error


def main():
    parser = argparse.ArgumentParser(description="Przelicza Hit@5, MRR@10 i Recall@10 z zapisanych pozycji.")
    parser.add_argument("--dataset", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        if args.dataset.resolve() == args.out.resolve():
            raise ValueError("Wybierz osobny plik wynikowy.")
        result = score(records(args.dataset))
        args.out.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
