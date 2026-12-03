#!/usr/bin/env bash
# Prepares the companion's local AI for the Unity editor on macOS (development only).
# The engines come from Homebrew; the models use the same pinned revisions as
# Tools/Prepare-LocalAI.ps1 and are checked against their upstream SHA-256 checksums.
# Files go to Runtime/AI/models, which Git ignores.
set -euo pipefail

project="$(cd "$(dirname "$0")/.." && pwd)"
models="$project/Runtime/AI/models"

# Unity started from Unity Hub does not inherit the shell PATH, so the game looks only here.
for engine in whisper-server llama-server; do
    found=""
    for folder in /opt/homebrew/bin /usr/local/bin; do
        if [ -x "$folder/$engine" ]; then found="$folder/$engine"; break; fi
    done
    if [ -z "$found" ]; then
        echo "Missing $engine. Install the engines with: brew install whisper.cpp llama.cpp" >&2
        exit 1
    fi
    echo "Engine: $found"
done
if command -v brew >/dev/null; then brew list --versions whisper.cpp llama.cpp || true; fi

mkdir -p "$models"
sha256() { shasum -a 256 "$1" | cut -d' ' -f1; }

# Repository, revision, file name and the SHA-256 that Hugging Face lists for that revision.
download() {
    local repo=$1 revision=$2 name=$3 hash=$4
    local target="$models/$name"
    if [ -f "$target" ] && [ "$(sha256 "$target")" = "$hash" ]; then
        echo "Present: $name"
        return
    fi
    echo "Downloading $name"
    curl -L --fail --progress-bar -o "$target.part" "https://huggingface.co/$repo/resolve/$revision/$name"
    if [ "$(sha256 "$target.part")" != "$hash" ]; then
        rm -f "$target.part"
        echo "Checksum mismatch: $name" >&2
        exit 1
    fi
    mv "$target.part" "$target"
}

download ggerganov/whisper.cpp 5359861c739e955e79d9a303bcbc70fb988958b1 ggml-base-q5_1.bin \
    422f1ae452ade6f30a004d7e5c6a43195e4433bc370bf23fac9cc591f01a8898
download ggml-org/whisper-vad 9ffd54a1e1ee413ddf265af9913beaf518d1639b ggml-silero-v5.1.2.bin \
    29940d98d42b91fbd05ce489f3ecf7c72f0a42f027e4875919a28fb4c04ea2cf
download bartowski/Qwen_Qwen3-1.7B-GGUF dcb19155b962dbb6389f4691a982043a8e651022 Qwen_Qwen3-1.7B-Q4_K_M.gguf \
    72c5c3cb38fa32d5256e2fe30d03e7a64c6c79e668ad84057e3bd66e250b24fb

echo "Local AI is ready for the macOS editor. Open the companion test scene and press Play."
