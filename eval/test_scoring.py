from io import StringIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from uuid import UUID

from generate_dataset import questions
from run_ragas import records, score


class RetrievalMetricsTests(unittest.TestCase):
    def setUp(self):
        self.ids = [str(UUID(int=n)) for n in range(1, 15)]

    def test_one_vote_per_document(self):
        result = score([
            {"expected_document_ids": [self.ids[1], self.ids[2]],
             "retrieved_document_ids": [self.ids[0], self.ids[0], self.ids[1]]},
            {"expected_document_ids": [self.ids[2]], "retrieved_document_ids": []},
        ])
        self.assertEqual({"count": 2, "hit@5": .5, "mrr@10": .25, "recall@10": .25}, result)

    def test_cutoff_is_ten_distinct_ids(self):
        for index in (0, 4, 5, 9, 10):
            with self.subTest(position=index+1):
                result = score([{"expected_document_ids": [self.ids[index]],
                                 "retrieved_document_ids": self.ids}])
                self.assertEqual(float(index < 5), result["hit@5"])
                self.assertEqual(1/(index+1) if index < 10 else 0, result["mrr@10"])
                self.assertEqual(float(index < 10), result["recall@10"])

    def test_unscored_input_is_rejected(self):
        for rows in [[], [{}], [{"expected_document_ids": self.ids, "query": "text"}],
                     [{"expected_document_ids": [], "retrieved_document_ids": []}]]:
            with self.assertRaises(ValueError):
                score(rows)

    def test_probe_groups_titles_without_replacement(self):
        corpus = "\n".join(json.dumps({"id": key, "title": title}) for key, title in [
            (self.ids[1], "Regulamin"), (self.ids[0], "  regulamin "), (self.ids[1], "Regulamin")
        ])
        self.assertEqual([{"query": "regulamin", "expected_document_ids": self.ids[:2]}],
                         questions(StringIO(corpus), 1))

    def test_exports_are_recomputed_and_incomplete_runs_are_rejected(self):
        with TemporaryDirectory() as root:
            path = Path(root) / "measure.json"
            case = {"expected_document_ids": [self.ids[1]], "retrieved_document_ids": self.ids}
            report = {"protocol": "retrieval-v1", "count": 1, "mrr@10": 1, "cases": [case]}
            path.write_text(json.dumps(report), encoding="utf-8-sig")
            self.assertEqual(.5, score(records(path))["mrr@10"])
            report["count"] = 2
            path.write_text(json.dumps(report), encoding="utf-8")
            with self.assertRaises(ValueError):
                score(records(path))


if __name__ == "__main__":
    unittest.main()
