# Dedao Brain CLI integration

This project integrates Dedao Brain through the existing local-command path.

## Selected plan

Use `tools/dedao-brain/invoke-dedao-brain.ps1` as a stable adapter:

- ASR calls the adapter with `-Mode transcribe -AudioFile "{audioFile}"`.
- Minutes generation can call the same adapter with `-Mode chat -PromptFile "{promptFile}"`.
- The real CLI executable and arguments stay configurable through environment variables.

## Environment variables

```powershell
$env:DEDAO_BRAIN_CLI = "cli_a1b2c3d4e5f6789012345678abcdef90"
$env:DEDAO_BRAIN_TRANSCRIBE_ARGS = 'transcribe --file "{audioFile}" --format json'
$env:DEDAO_BRAIN_CHAT_ARGS = 'chat --input "{promptFile}"'
```

If the developer-mode CLI exposes different subcommands, change only
`DEDAO_BRAIN_TRANSCRIBE_ARGS` or `DEDAO_BRAIN_CHAT_ARGS`.

The adapter accepts either plain text output or JSON output. For transcription,
the app can parse JSON shaped like:

```json
{
  "segments": [
    { "start": 0, "end": 5, "speaker": "Speaker 1", "text": "..." }
  ]
}
```

For minutes/chat generation, the app accepts plain text or JSON with one of
`text`, `result`, `content`, `answer`, or `message`.
