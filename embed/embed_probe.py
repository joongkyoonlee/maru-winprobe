"""Maru 기억 엔진(384차원 임베딩) 실측 프로브.

확인 대상: Maru 데몬의 임베딩 검색이 쓰는 384차원 공개 모델을
  1) 처음 쓸 때 내려받고 SHA-256을 기록하는 경로,
  2) ONNX Runtime CPU 추론,
  3) 결과가 모델 카드의 공개 기준값과 맞는지(재현성),
  4) 한국어 기억 검색 순위,
  5) 내려받은 뒤 오프라인 재사용
이 이 PC에서 실제로 되는지 본다.

기본 모델은 Aside가 쓰는 것과 같은 hotchpotch/bekko-embedding-v1-a8m(MIT, 384차원)이다.
Maru가 다른 384차원 모델을 쓴다면 --model 로 바꿔 넣는다. 이때 E4(모델 카드 기준값)는 bekko 전용이라 SKIP 된다.

사용: python embed_probe.py [--model REPO] [--out results] [--model-dir 로컬폴더(시험용)]
필요: pip install onnxruntime tokenizers huggingface_hub numpy
"""
import argparse, hashlib, json, os, platform, sys, time

import numpy as np

RESULTS = []


def record(rid, name, status, detail):
    RESULTS.append({"id": rid, "name": name, "status": status, "detail": detail})
    print(f"[{status}] {rid} {name} - {detail}", flush=True)


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


class Embedder:
    def __init__(self, onnx_path, tokenizer_path, max_len):
        import onnxruntime as ort
        from tokenizers import Tokenizer
        so = ort.SessionOptions()
        so.log_severity_level = 3
        self.sess = ort.InferenceSession(onnx_path, so, providers=["CPUExecutionProvider"])
        self.inputs = [i.name for i in self.sess.get_inputs()]
        self.outputs = [(o.name, o.shape) for o in self.sess.get_outputs()]
        self.tok = Tokenizer.from_file(tokenizer_path)
        self.set_max_len(max_len)

    def set_max_len(self, n):
        self.max_len = n
        self.tok.enable_truncation(max_length=n)
        pad_id = self.tok.token_to_id("<pad>")
        if pad_id is None:
            pad_id = self.tok.token_to_id("[PAD]") or 0
        self.tok.enable_padding(pad_id=pad_id)

    def encode(self, texts, normalize=True):
        encs = self.tok.encode_batch(texts)
        ids = np.array([e.ids for e in encs], dtype=np.int64)
        mask = np.array([e.attention_mask for e in encs], dtype=np.int64)
        feed = {}
        for name in self.inputs:
            if name == "input_ids":
                feed[name] = ids
            elif name == "attention_mask":
                feed[name] = mask
            elif name == "token_type_ids":
                feed[name] = np.zeros_like(ids)
            else:
                raise RuntimeError(f"알 수 없는 입력 {name}")
        outs = self.sess.run(None, feed)
        # 문장 임베딩(2차원)이 있으면 그대로, 없으면 토큰 임베딩(3차원)을 평균 풀링(모델의 1_Pooling 설정: mean)
        emb = next((o for o in outs if o.ndim == 2), None)
        if emb is None:
            tok = next(o for o in outs if o.ndim == 3)
            m = mask[..., None].astype(np.float32)
            emb = (tok * m).sum(1) / np.clip(m.sum(1), 1e-9, None)
        emb = emb.astype(np.float32)
        if normalize:
            emb = emb / np.linalg.norm(emb, axis=1, keepdims=True)
        return emb, int(mask.sum(1).max())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", default="hotchpotch/bekko-embedding-v1-a8m")
    ap.add_argument("--onnx-file", default="onnx/model.onnx")
    ap.add_argument("--out", default="results")
    ap.add_argument("--model-dir", default=None, help="이미 받은 로컬 폴더(내려받기 생략, 시험용)")
    ap.add_argument("--max-len", type=int, default=512)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    env = f"OS={platform.platform()}, Python={platform.python_version()}, model={a.model}"
    try:
        import onnxruntime as ort
        env += f", onnxruntime={ort.__version__}"
    except Exception as e:  # noqa
        record("E0", "onnxruntime 로드", "FAIL", repr(e))
        return finish(a.out, env)
    print("환경:", env)
    is_bekko = a.model == "hotchpotch/bekko-embedding-v1-a8m"

    # E1 내려받기 + SHA-256 기록 + 허브가 알려준 해시와 대조
    files = [a.onnx_file, "tokenizer.json"]
    paths = {}
    if a.model_dir:
        for f in files:
            paths[f] = os.path.join(a.model_dir, f)
        record("E1", "모델 내려받기·해시 기록", "SKIP", f"로컬 폴더 사용: {a.model_dir}")
    else:
        try:
            from huggingface_hub import hf_hub_download, HfApi
            t0 = time.time()
            for f in files:
                paths[f] = hf_hub_download(a.model, f)
            dl = time.time() - t0
            manifest = {f: {"path": p, "bytes": os.path.getsize(p), "sha256": sha256(p)} for f, p in paths.items()}
            remote = {}
            try:
                for info in HfApi().get_paths_info(a.model, files):
                    lfs = getattr(info, "lfs", None)
                    if lfs is not None:
                        remote[info.path] = lfs.sha256 if hasattr(lfs, "sha256") else lfs["sha256"]
            except Exception as e:  # noqa
                remote = {"error": repr(e)}
            mism = [f for f in files if f in remote and remote[f] != manifest[f]["sha256"]]
            with open(os.path.join(a.out, "embed-manifest.json"), "w", encoding="utf-8") as fp:
                json.dump({"model": a.model, "files": manifest, "hub_lfs_sha256": remote}, fp, ensure_ascii=False, indent=1)
            checked = [f for f in files if f in remote]
            status = "PASS" if not mism and checked else ("FAIL" if mism else "PASS")
            detail = f"{dl:.1f}s, " + ", ".join(f"{f} {manifest[f]['bytes']:,}B sha256={manifest[f]['sha256'][:16]}…" for f in files)
            detail += f" / 허브 해시 대조 {len(checked)}개, 불일치 {len(mism)}개"
            record("E1", "모델 내려받기·해시 기록", status, detail)
        except Exception as e:
            record("E1", "모델 내려받기·해시 기록", "FAIL", repr(e))
            return finish(a.out, env)

    # E2 ONNX 세션
    try:
        t0 = time.time()
        emb = Embedder(paths[a.onnx_file], paths["tokenizer.json"], a.max_len)
        record("E2", "ONNX Runtime CPU 로드", "PASS", f"{time.time()-t0:.2f}s, 입력={emb.inputs}, 출력={emb.outputs}")
    except Exception as e:
        record("E2", "ONNX Runtime CPU 로드", "FAIL", repr(e))
        return finish(a.out, env)

    # E3 차원·정규화
    v, _ = emb.encode(["Maru 기억 엔진 시험 문장입니다."])
    ok = v.shape == (1, 384) and np.isfinite(v).all() and abs(float(np.linalg.norm(v)) - 1) < 1e-4
    record("E3", "출력 384차원·유한값·L2 정규화", "PASS" if ok else "FAIL", f"shape={v.shape}, norm={float(np.linalg.norm(v)):.6f}")

    # E4 모델 카드 공개 기준값 재현(bekko a8m 전용, 허용 오차 ±0.03: 카드도 '백엔드별로 조금 다름'이라 명시)
    if is_bekko:
        q = "What are the characteristics of sushi?"
        docs = ["A warm noodle soup served in broth with sliced toppings.",
                "天ぷらは魚や野菜に衣をつけて揚げた料理です。",
                "Une fine crepe garnie de sucre, de beurre ou de fruits.",
                "A Japanese dish made with vinegared rice, often shaped with seafood, vegetables, or egg."]
        ref = np.array([0.3085, 0.2716, 0.2750, 0.4738])
        qv, _ = emb.encode([q]); dv, _ = emb.encode(docs)
        s = (qv @ dv.T)[0]
        corpus = ["Sushi is a Japanese dish of vinegared rice topped with seafood.",
                  "The Eiffel Tower is a wrought-iron lattice tower in Paris, France.",
                  "Mount Fuji is the highest mountain in Japan, at 3,776 meters.",
                  "Python is a programming language known for its readability.",
                  "La Sagrada Família es una basílica de Barcelona diseñada por Antoni Gaudí."]
        cv, _ = emb.encode(corpus); fv, _ = emb.encode(["日本で一番高い山は？"])
        fs = (fv @ cv.T)[0]
        diff = float(np.abs(s - ref).max())
        ok = int(s.argmax()) == 3 and diff <= 0.03 and int(fs.argmax()) == 2 and abs(float(fs[2]) - 0.609) <= 0.03
        record("E4", "모델 카드 기준값 재현", "PASS" if ok else "FAIL",
               f"스시 점수={np.round(s,4).tolist()} 기준={ref.tolist()} 최대차={diff:.4f}; 후지산 1위={int(fs.argmax())} 점수={fs[2]:.3f}(기준 0.609)")
    else:
        record("E4", "모델 카드 기준값 재현", "SKIP", "bekko a8m 외 모델은 공개 기준값이 이 스크립트에 없음")

    # E5 한국어 기억 검색(질문마다 정답 기억 1개)
    memories = ["다음 주 화요일 팀 회의를 오후 3시로 옮겼다.",
                "사용자는 보고서를 한글(HWPX) 형식으로 받기를 원한다.",
                "서울 사무실 와이파이 비밀번호는 금고에 저장했다.",
                "점심은 회사 근처 국밥집을 자주 간다.",
                "프로젝트 마감일은 12월 15일이다."]
    queries = [("회의 시간이 언제로 바뀌었지?", 0), ("문서는 어떤 파일 형식으로 줘야 해?", 1),
               ("와이파이 암호 어디 있어?", 2), ("이 일은 언제까지 끝내야 해?", 4)]
    mv, _ = emb.encode(memories)
    hits, det = 0, []
    for qq, gold in queries:
        qv, _ = emb.encode([qq]); sc = (qv @ mv.T)[0]; top = int(sc.argmax()); hits += top == gold
        det.append(f"'{qq}'→{top}({sc[top]:.3f}){'✓' if top == gold else '✗ 정답 ' + str(gold)}")
    # 모델 품질 편차를 감안해 4문항 중 3개 이상이면 통과로 본다(정확한 적중 수는 그대로 기록)
    record("E5", "한국어 기억 검색 1위 정답(4문항 중 3개 이상)", "PASS" if hits >= len(queries) - 1 else "FAIL", f"{hits}/{len(queries)} " + "; ".join(det))

    # E6 마트료시카 256차원 절단 후에도 1위 유지
    keep = 0
    for qq, gold in queries:
        qv, _ = emb.encode([qq], normalize=False)
        q2 = qv[:, :256] / np.linalg.norm(qv[:, :256], axis=1, keepdims=True)
        m2, _ = emb.encode(memories, normalize=False); m2 = m2[:, :256] / np.linalg.norm(m2[:, :256], axis=1, keepdims=True)
        keep += int((q2 @ m2.T)[0].argmax()) == gold
    record("E6", "256차원으로 줄여도 1위 유지(384차원 적중 수 이상)", "PASS" if keep >= hits else "FAIL", f"256차원 {keep}/{len(queries)}, 384차원 {hits}/{len(queries)}")

    # E7 같은 입력 → 같은 출력(결정성)
    v1, _ = emb.encode(memories); v2, _ = emb.encode(memories)
    d = float(np.abs(v1 - v2).max())
    record("E7", "같은 입력 반복 시 동일 출력", "PASS" if d < 1e-6 else "FAIL", f"최대 차이={d:.2e}")

    # E8 긴 입력: 최대 길이 512 절단과 2048 처리
    long_text = "마루 브라우저의 기억 엔진은 사용자의 작업 기록을 로컬에 저장하고 검색한다. " * 120
    try:
        t0 = time.time(); _, n512 = emb.encode([long_text]); t512 = time.time() - t0
        emb.set_max_len(2048); t0 = time.time(); _, n2k = emb.encode([long_text]); t2k = time.time() - t0
        emb.set_max_len(a.max_len)
        record("E8", "긴 입력 절단(512)·확장(2048)", "PASS" if n512 == 512 and n2k > 512 else "FAIL",
               f"512설정 토큰={n512} {t512*1000:.0f}ms / 2048설정 토큰={n2k} {t2k*1000:.0f}ms")
    except Exception as e:
        emb.set_max_len(a.max_len)
        record("E8", "긴 입력 절단(512)·확장(2048)", "FAIL", repr(e))

    # E9 처리량(짧은 문장 64개 묶음)
    batch = [f"기억 항목 {i}: 사용자가 {i}번째로 연 문서의 요약입니다." for i in range(64)]
    emb.encode(batch[:4])
    t0 = time.time(); emb.encode(batch); dt = time.time() - t0
    record("E9", "CPU 처리량(참고치)", "PASS", f"64문장 {dt*1000:.0f}ms = {64/dt:.0f} 문장/초")

    # E10 오프라인 재사용(내려받은 뒤 네트워크 없이 캐시에서 다시 찾기)
    if a.model_dir:
        record("E10", "오프라인 캐시 재사용", "SKIP", "로컬 폴더 모드")
    else:
        try:
            from huggingface_hub import hf_hub_download
            again = {f: hf_hub_download(a.model, f, local_files_only=True) for f in files}
            same = all(sha256(again[f]) == sha256(paths[f]) for f in files)
            record("E10", "오프라인 캐시 재사용", "PASS" if same else "FAIL", "local_files_only=True로 다시 찾음, 해시 동일=" + str(same))
        except Exception as e:
            record("E10", "오프라인 캐시 재사용", "FAIL", repr(e))
    return finish(a.out, env)


def finish(out, env):
    p = sum(r["status"] == "PASS" for r in RESULTS); f = sum(r["status"] == "FAIL" for r in RESULTS); s = sum(r["status"] == "SKIP" for r in RESULTS)
    with open(os.path.join(out, "embed.json"), "w", encoding="utf-8") as fp:
        json.dump({"probe": "embed", "env": env, "pass": p, "fail": f, "skip": s, "results": RESULTS}, fp, ensure_ascii=False, indent=1)
    print(f"RESULT embed PASS={p} FAIL={f} SKIP={s}")
    return 0 if f == 0 else 1


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
