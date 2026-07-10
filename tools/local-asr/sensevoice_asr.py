import json
import os
import re
import sys
import io
import tempfile
import traceback
import wave
from ast import literal_eval
from pathlib import Path

# 强制 stdout/stderr 使用 UTF-8 编码，避免 Windows 控制台代码页 (GBK) 导致乱码
if hasattr(sys.stdout, 'buffer'):
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', errors='replace')
    sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding='utf-8', errors='replace')

# 长音频分片时长（秒），超过此长度的音频会被切分处理，避免 ONNX 内存不足
CHUNK_DURATION_SECONDS = 30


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
            batch_size=int(os.environ.get("MEETING_MINUTES_ASR_BATCH_SIZE", "2")),
            quantize=os.environ.get("MEETING_MINUTES_ASR_QUANTIZE", "true").lower() != "false",
        )

        duration = get_audio_duration(audio_file)
        if duration <= 0.2 or audio_file.stat().st_size < 4096:
            print(json.dumps({"segments": []}, ensure_ascii=False))
            return 0

        if duration > CHUNK_DURATION_SECONDS:
            result = transcribe_in_chunks(model, audio_file, duration)
        else:
            result = transcribe_single(model, audio_file)

        print(json.dumps(normalize_result(result), ensure_ascii=False))
        return 0
    except Exception as exc:
        payload = {
            "error": str(exc),
            "traceback": traceback.format_exc(limit=8),
        }
        print(json.dumps(payload, ensure_ascii=False), file=sys.stderr)
        return 1


def get_audio_duration(audio_file: Path) -> float:
    """获取音频文件时长（秒），支持 PCM 和 IEEE float 格式。"""
    try:
        with wave.open(str(audio_file), "rb") as wf:
            return wf.getnframes() / wf.getframerate()
    except Exception:
        pass
    # wave 模块不支持 format=3 (IEEE float)，尝试用 soundfile 读取
    try:
        import soundfile as sf
        info = sf.info(str(audio_file))
        return info.duration
    except Exception:
        return 0


def transcribe_in_chunks(model, audio_file: Path, duration: float):
    """将长音频按固定时长逐片读取并转写，避免一次性加载整个文件到内存。"""
    # 尝试用标准 wave 模块读取（PCM 格式）
    try:
        return _chunk_with_wave(model, audio_file)
    except Exception:
        pass
    # wave 模块不支持的格式（如 IEEE float），回退到 soundfile
    return _chunk_with_soundfile(model, audio_file, duration)


def transcribe_single(model, audio_file: Path):
    """Normalize short audio before ASR so float/stereo WAV files are readable."""
    try:
        import soundfile as sf

        audio, sr = sf.read(str(audio_file), dtype="float32", always_2d=False)
        if getattr(audio, "ndim", 1) > 1:
            audio = audio.mean(axis=1)

        if is_effectively_empty(audio):
            return {"segments": []}

        audio, model_sr = resample_for_model(audio, sr)
        with tempfile.TemporaryDirectory() as tmp_dir:
            normalized_path = Path(tmp_dir) / "normalized.wav"
            write_wav(normalized_path, audio, model_sr)
            return model(str(normalized_path), language="auto", use_itn=True)
    except Exception:
        return model(str(audio_file), language="auto", use_itn=True)


def _chunk_with_wave(model, audio_file: Path):
    """使用 wave 模块逐片读取 PCM 格式音频。"""
    with wave.open(str(audio_file), "rb") as wf:
        sr = wf.getframerate()
        n_channels = wf.getnchannels()
        sampwidth = wf.getsampwidth()
        total_frames = wf.getnframes()
        chunk_frames = int(CHUNK_DURATION_SECONDS * sr)
        all_results = []
        failed_chunks = []
        chunk_index = 0

        with tempfile.TemporaryDirectory() as tmp_dir:
            while wf.tell() < total_frames:
                frames_to_read = min(chunk_frames, total_frames - wf.tell())
                raw_frames = wf.readframes(frames_to_read)
                audio = decode_pcm(raw_frames, sampwidth)
                if audio is None:
                    raise ValueError("unsupported sample width")

                if n_channels > 1:
                    audio = audio.reshape(-1, n_channels).mean(axis=1)

                audio, model_sr = resample_for_model(audio, sr)
                if is_effectively_empty(audio):
                    chunk_index += 1
                    continue

                offset_seconds = chunk_index * CHUNK_DURATION_SECONDS
                chunk_path = Path(tmp_dir) / f"chunk_{chunk_index}.wav"
                write_wav(chunk_path, audio, model_sr)

                try:
                    chunk_result = model(str(chunk_path), language="auto", use_itn=True)
                    all_results.append(normalize_result(adjust_timestamps(chunk_result, offset_seconds)))
                except Exception as exc:
                    failed_chunks.append({"chunk": chunk_index, "error": str(exc)})
                chunk_index += 1

    return merge_chunk_results(all_results, failed_chunks)


def _chunk_with_soundfile(model, audio_file: Path, duration: float):
    """使用 soundfile 逐片读取音频（支持 IEEE float 等格式）。"""
    import numpy as np
    import soundfile as sf

    info = sf.info(str(audio_file))
    sr = info.samplerate
    chunk_samples = int(CHUNK_DURATION_SECONDS * sr)
    total_samples = info.frames
    all_results = []
    failed_chunks = []
    chunk_index = 0

    with tempfile.TemporaryDirectory() as tmp_dir:
        with sf.SoundFile(str(audio_file), "r") as f:
            while f.tell() < total_samples:
                frames_to_read = min(chunk_samples, total_samples - f.tell())
                audio = f.read(frames_to_read, dtype="float32")

                if audio.ndim > 1:
                    audio = audio.mean(axis=1)

                audio, model_sr = resample_for_model(audio, sr)
                if is_effectively_empty(audio):
                    chunk_index += 1
                    continue

                offset_seconds = chunk_index * CHUNK_DURATION_SECONDS
                chunk_path = Path(tmp_dir) / f"chunk_{chunk_index}.wav"
                write_wav(chunk_path, audio, model_sr)

                try:
                    chunk_result = model(str(chunk_path), language="auto", use_itn=True)
                    all_results.append(normalize_result(adjust_timestamps(chunk_result, offset_seconds)))
                except Exception as exc:
                    failed_chunks.append({"chunk": chunk_index, "error": str(exc)})
                chunk_index += 1

    return merge_chunk_results(all_results, failed_chunks)


def decode_pcm(raw_frames: bytes, sampwidth: int):
    """将 PCM 原始字节解码为 float32 numpy 数组。"""
    import numpy as np

    if sampwidth == 2:
        return np.frombuffer(raw_frames, dtype=np.int16).astype(np.float32) / 32768.0
    if sampwidth == 4:
        return np.frombuffer(raw_frames, dtype=np.int32).astype(np.float32) / 2147483648.0
    return None


def write_wav(path: Path, audio, sr: int):
    """将 float32 numpy 数组写入 16-bit WAV 文件。"""
    import numpy as np
    import wave

    audio_int16 = (np.clip(audio, -1.0, 1.0) * 32767).astype(np.int16)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(audio_int16.tobytes())


def resample_for_model(audio, sr: int):
    target_sr = int(os.environ.get("MEETING_MINUTES_ASR_SAMPLE_RATE", "16000"))
    if sr == target_sr:
        return audio, sr

    import numpy as np

    if audio is None or len(audio) == 0:
        return audio, target_sr

    duration = len(audio) / float(sr)
    target_length = max(1, int(round(duration * target_sr)))
    source_x = np.linspace(0.0, duration, num=len(audio), endpoint=False)
    target_x = np.linspace(0.0, duration, num=target_length, endpoint=False)
    return np.interp(target_x, source_x, audio).astype(np.float32), target_sr


def is_effectively_empty(audio) -> bool:
    """Return True for empty or near-silent chunks that can make SenseVoice fail."""
    try:
        import numpy as np

        if audio is None or len(audio) == 0:
            return True

        return float(np.max(np.abs(audio))) < 1e-5
    except Exception:
        return False


def adjust_timestamps(result, offset_seconds: float):
    """为分片结果中的时间戳添加偏移量。"""
    if not isinstance(result, dict):
        return result

    for key in ("sentences", "segments", "result"):
        items = result.get(key)
        if isinstance(items, list):
            for item in items:
                if isinstance(item, dict):
                    for time_key in ("start", "begin_time", "start_time"):
                        if time_key in item:
                            item[time_key] = (item[time_key] or 0) + offset_seconds
                    for time_key in ("end", "end_time"):
                        if time_key in item:
                            item[time_key] = (item[time_key] or 0) + offset_seconds
            break

    if not any(isinstance(result.get(key), list) and result.get(key) for key in ("sentences", "segments", "result")):
        if result.get("text") or result.get("sentence") or result.get("raw_text"):
            result.setdefault("start", offset_seconds)
            result.setdefault("end", offset_seconds)

    return result


def merge_chunk_results(results, failed_chunks=None):
    """合并多个分片转写结果。"""
    if not results:
        return {"segments": [], "warnings": failed_chunks or []}
    if len(results) == 1:
        if failed_chunks and isinstance(results[0], dict):
            results[0]["warnings"] = failed_chunks
        return results[0]

    merged = {}
    for key in ("sentences", "segments", "result"):
        items = []
        for r in results:
            if isinstance(r, dict) and key in r and isinstance(r[key], list):
                items.extend(r[key])
        if items:
            merged[key] = items
            break

    if failed_chunks:
        merged["warnings"] = failed_chunks

    return merged if merged else results[0]


def normalize_result(result):
    segments = []
    for item in as_items(result):
        if not isinstance(item, dict):
            continue

        text = clean_text(item.get("text") or item.get("sentence") or item.get("raw_text") or item.get("transcript") or "")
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

    if not segments and isinstance(result, dict):
        has_structured_empty_result = any(
            isinstance(result.get(key), list)
            for key in ("sentences", "segments", "result")
        )
        has_plain_text = any(result.get(key) for key in ("text", "sentence", "raw_text", "transcript"))
        if has_structured_empty_result and not has_plain_text:
            return {"segments": []}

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
            if isinstance(nested, list) and nested:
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
