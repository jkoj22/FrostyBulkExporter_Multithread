# AudioParity

Bit-exactness + thread-safety checks for the bulk exporter's audio path.

It compares the optimised implementations against snapshots of the previous ones:

| Check | What it compares |
|---|---|
| `Pcm16b` | old `NativeReader`-based decode vs `FastAudioReader` decode, over a grid of channel counts / frame counts |
| `XAS` | old decode vs optimised decode, over a grid of channel counts / block counts |
| `WAV` | bytes produced by the old per-frame `WAV` writer vs the new `WavWriter`, over channel counts / frame counts / sample rates |
| `Ealayer3Pool` | pool behaviour parity, that private DLL copies were created (16 slots), and an 8-thread stress run |

The older reference implementations live in `OldDecoders.cs` / `OldWav.cs` and are
verbatim snapshots of the code that the exporter used before this change.

## Run

```
tools\AudioParity\bin\<platform>\<config>\AudioParity.exe [output-directory]
```

Exit code is 0 only when every check passes. `ealayer3.dll` is copied next to the
executable by the project so the pool's private-copy code path gets exercised.

## Build

It builds like any other project in this repository
(`AudioParity.csproj` → `Release - Final` / `x64`, per the repository README).
