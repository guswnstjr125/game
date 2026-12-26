# IMP-109 PRQ-FIX-01 — Isolated PM Verification Evidence Branch

- **Branch:** `evidence/imp-109-prq-fix-01` (orphan branch, **0 parent commits**, **0 product source files**)
- **Target Issue / Draft PR:** `#424` / `#425` (product HEAD `e5353df7069cf277de71db7a18c592578fb9e5ee`, Tree `5c01c2bb13afa6fc20565c0d5a9ae4ef053930cd`)
- **Authorization:** Limited user approval for isolated temporary evidence branch to enable PM independent verification. Delete only after PM review completion and separate user deletion approval.
- **Immutability:** Existing originals (`IMP-109_PRQ-FIX-01_PM_PACKAGE.zip`, 10 GUI JPGs, `SHA256SUMS.csv`, `10_E3_SAME_SEED_RUNS.csv`) are copied byte-for-byte without modification (`.gitattributes` sets `* -text`).

## 1. Directory Layout

```text
.gitattributes
README.md
evidence/
  original/                       # Byte-identical originals (13 files)
    IMP-109_PRQ-FIX-01_PM_PACKAGE.zip
    SHA256SUMS.csv
    10_E3_SAME_SEED_RUNS.csv
    gui/                          # 10 key Windows GUI JPGs
  transport/                      # Reversible ASCII Base64 parts (<= 16,384 chars each)
    zip/                          # 374 parts
    manifest/                     # 2 parts
    e3/                           # 51 parts
    gui/<image_stem>/             # 9..16 parts per JPG
  index/
    EVIDENCE_INDEX.json           # Original catalog (13 items)
    TRANSPORT_INDEX.json          # Master transport catalog
    transport/                    # Per-target compact sub-indices (< 16 KB each)
```

## 2. Originals & Transport Summary

| Evidence ID | Original Path | Bytes | SHA-256 | Base64 Parts | Sub-Index Path(s) |
|---|---|---:|---|---:|---|
| `EV-E4-ZIP` | `evidence/original/IMP-109_PRQ-FIX-01_PM_PACKAGE.zip` | 4,586,684 | `4a45c1ef2157ff61d325d7cff43857a0932ec1503787f90865afb424b1b8689c` | 374 | `evidence/index/transport/zip-part-01.json, evidence/index/transport/zip-part-02.json, evidence/index/transport/zip-part-03.json, evidence/index/transport/zip-part-04.json, evidence/index/transport/zip-part-05.json, evidence/index/transport/zip-part-06.json` |
| `EV-E4-MANIFEST` | `evidence/original/SHA256SUMS.csv` | 22,017 | `5ebf50dab328bcc7aab67dbdfb9b38c400d901eaf12ea6119f354a9536ac70c9` | 2 | `evidence/index/transport/manifest.json` |
| `EV-E4-E3-CSV` | `evidence/original/10_E3_SAME_SEED_RUNS.csv` | 618,356 | `95e774e030d2e4fe5cfb940ac3e6b43e7ff6df895a4b0915c28acb00a310d717` | 51 | `evidence/index/transport/e3.json` |
| `EV-E4-GUI-K05` | `evidence/original/gui/K05_before_boss_attack.jpg` | 143,836 | `b42cb41f417aa8df04778bc08549bf077d35ecd3ee1c2631187fffeb06a1ebda` | 12 | `evidence/index/transport/gui/K05_before_boss_attack.json` |
| `EV-E4-GUI-K06` | `evidence/original/gui/K06_after_boss_attack.jpg` | 175,999 | `ea8f0dd1729e82da8cc593a667ad40134f14a184f09e29ffb72d10d682cdcf10` | 15 | `evidence/index/transport/gui/K06_after_boss_attack.json` |
| `EV-E4-GUI-K08` | `evidence/original/gui/K08_log_attack_mark.jpg` | 192,292 | `a30f04a183471305ab99133274ef5ace13dc4b23a1b0829a59bdc07e32eb85c2` | 16 | `evidence/index/transport/gui/K08_log_attack_mark.json` |
| `EV-E4-GUI-K10` | `evidence/original/gui/K10_after_counter.jpg` | 161,481 | `dc8425988181cc219cbcf76e7f9d79f56cef71edf7e6978953042bef35aa16bc` | 14 | `evidence/index/transport/gui/K10_after_counter.json` |
| `EV-E4-GUI-K11` | `evidence/original/gui/K11_log_counter_mark.jpg` | 176,465 | `8da636234f7b36848c490fad66053f540de479304018df604c548ef4636ba7a2` | 15 | `evidence/index/transport/gui/K11_log_counter_mark.json` |
| `EV-E4-GUI-K14` | `evidence/original/gui/K14_before_last.jpg` | 159,229 | `c6da24310b1b26de4ab92e6587d9b161081fd24ecc2471ff37fd6ad0bedb1dbe` | 13 | `evidence/index/transport/gui/K14_before_last.json` |
| `EV-E4-GUI-K15` | `evidence/original/gui/K15_reward.jpg` | 128,896 | `80b8d7b97193af7339f552d584103d6363d728aa1f14a18535b62a68581584d8` | 11 | `evidence/index/transport/gui/K15_reward.json` |
| `EV-E4-GUI-K16` | `evidence/original/gui/K16_floor2_map.jpg` | 103,759 | `43526501612d8e0fa7cee1ff069183e64d4555e8de89b7396ec29a4ac6a17d3e` | 9 | `evidence/index/transport/gui/K16_floor2_map.json` |
| `EV-E4-GUI-K17` | `evidence/original/gui/K17_slot_enemy.jpg` | 162,709 | `8f5a700ee39c34aaa4b812b4c942a5f0f413c306363f1e22df3d4d448b5ec693` | 14 | `evidence/index/transport/gui/K17_slot_enemy.json` |
| `EV-E4-GUI-K18` | `evidence/original/gui/K18_log_slot_enemy.jpg` | 177,128 | `f0c8c4269d124823e10d1c817d10ec697798e65a6e41f2f55acc1d8b5e4596ce` | 15 | `evidence/index/transport/gui/K18_log_slot_enemy.json` |

- **Total originals:** 13 files
- **Total Base64 transport parts:** 561 files (max `16,384` bytes/part, 4-char Base64 aligned, pure ASCII with no headers or newlines)

## 3. PM Lookup & Reassembly Procedure

1. **Direct original lookup (replace `<REF>` with commit SHA or `evidence/imp-109-prq-fix-01`):**
   - Contents API: `https://api.github.com/repos/guswnstjr125/game/contents/<path>?ref=<REF>`
   - Git Blob API: `https://api.github.com/repos/guswnstjr125/game/git/blobs/<blob_sha>`
   - Raw URL: `https://raw.githubusercontent.com/guswnstjr125/game/<REF>/<path>`
2. **Text-based lossless Base64 restoration (when binary access is restricted):**
   - Read `evidence/index/TRANSPORT_INDEX.json` and the target's sub-index JSON(s) under `evidence/index/transport/`.
   - Fetch each `part-XXXX.b64.txt` in order `1..N`, verify each part's byte count and SHA-256, concatenate without separators, and Base64-decode:

```python
import base64, hashlib, json, pathlib

sub_indices = ["evidence/index/transport/manifest.json"]  # replace with target sub-index list
b64 = []
for si in sub_indices:
    meta = json.loads(pathlib.Path(si).read_text("utf-8"))
    for p in meta["parts"]:
        raw_part = pathlib.Path(p["path"]).read_bytes()
        assert hashlib.sha256(raw_part).hexdigest() == p["sha256"]
        b64.append(raw_part.decode("ascii"))
decoded = base64.b64decode("".join(b64), validate=True)
assert len(decoded) == meta["expected_decoded_bytes"]
assert hashlib.sha256(decoded).hexdigest() == meta["expected_decoded_sha256"]
```
