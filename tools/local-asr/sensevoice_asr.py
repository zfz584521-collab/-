import json
import os
import re
import sys
import traceback
from ast import literal_eval
from pathlib import Path


def main() -> int:
    if len(sys.argv) < 2:
        print(json.dumps({"error": "missing audio file"}, ensure_ascii=False), file=sys.stderr)
        return 2

    audio_file = Path(sys.argv[1]).resolve()
    if not audio_file.exists():
        print(json.dumps({"error": f"audio file not found: {audio_file}"}, ensure_ascii=False), file=sys.stderr)
        return 2

    try:
        from funasr_onnx import SenseVoiceSmall

        model = SenseVoiceSmall(
            model_dir=resolve_model_dir(),
            batch_size=int(os.environ.get("MEETING_MINUTES_ASR_BATCH_SIZE", "10")),
            quantize=os.environ.get("MEETING_MINUTES_ASR_QUANTIZE", "true").lower() != "false",
        )
        result = model(str(audio_file), language="auto", use_itn=True)
        print(json.dumps(normalize_result(result), ensure_ascii=False))
        return 0
    except Exception as exc:
        payload = {
            "error": str(exc),
            "traceback": traceback.format_exc(limit=8),
        }
        print(json.dumps(payload, ensure_ascii=False), file=sys.stderr)
        return 1


def normalize_result(result):
    segments = []
    for item in as_items(result):
        if not isinstance(item, dict):
            continue

        text = clean_text(item.get("text") or item.get("sentence") or item.get("raw_text") or "")
        if not text:
            continue

        start, end = read_times(item)
        segments.append(
            {
                "start": start,
                "end": end,
                "speaker": str(item.get("speaker") or item.get("spk") or "Speaker 1"),
                "text": text,
            }
        )

    if not segments:
        text = clean_text(str(result))
        if text:
            segments.append({"start": 0, "end": 0, "speaker": "Speaker 1", "text": text})

    return {"segments": segments}


def resolve_model_dir():
    configured = os.environ.get("MEETING_MINUTES_ASR_MODEL")
    if configured:
        return configured

    cached = Path.home() / ".cache" / "modelscope" / "iic" / "SenseVoiceSmall"
    if cached.exists():
        return str(cached)

    return "iic/SenseVoiceSmall"


def as_items(value):
    if isinstance(value, list):
        return value
    if isinstance(value, dict):
        for key in ("sentences", "segments", "result"):
            nested = value.get(key)
            if isinstance(nested, list):
                return nested
        return [value]
    return []


def read_times(item):
    start = to_seconds(item.get("start") or item.get("begin_time") or item.get("start_time") or 0)
    end = to_seconds(item.get("end") or item.get("end_time") or 0)
    return start, end


def to_seconds(value):
    if isinstance(value, (int, float)):
        return value / 1000 if value > 1000 else value
    return 0


def clean_text(text):
    text = str(text).strip()
    if (text.startswith("[") and text.endswith("]")) or (text.startswith("(") and text.endswith(")")):
        try:
            parsed = literal_eval(text)
            if isinstance(parsed, (list, tuple)):
                text = " ".join(str(item) for item in parsed)
        except Exception:
            pass

    text = re.sub(r"<\|[^|]+?\|>", "", text)
    return text.strip()


if __name__ == "__main__":
    raise SystemExit(main())
