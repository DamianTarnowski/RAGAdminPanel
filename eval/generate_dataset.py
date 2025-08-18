#!/usr/bin/env python3
import argparse, json, random

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--corpus', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--size', type=int, default=200)
    args = ap.parse_args()

    docs = []
    with open(args.corpus, 'r', encoding='utf-8') as f:
        for line in f:
            try:
                docs.append(json.loads(line))
            except: pass

    random.seed(42)
    samples = []
    for _ in range(min(args.size, len(docs))):
        d = random.choice(docs)
        title = d.get('title') or ''
        content = (d.get('content') or '')
        question = f"O czym jest dokument: {title}?"
        golden = title if title else (content[:120] + '...')
        sample = {
            'question': question,
            'golden_answer': golden,
            'citations': [{'doc_id': d.get('id'), 'span': title[:50]}]
        }
        samples.append(sample)

    with open(args.out, 'w', encoding='utf-8') as out:
        for s in samples:
            out.write(json.dumps(s, ensure_ascii=False) + '\n')

if __name__ == '__main__':
    main()




