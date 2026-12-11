# Better Fusion `.csproj` Integration

`LabFusion/LabFusion.csproj` imports `BetterFusion/BetterFusion.props` cleanly before `</Project>`:

```xml
  <Import Project="$(MSBuildThisFileDirectory)..\BetterFusion\BetterFusion.props" Condition="Exists('$(MSBuildThisFileDirectory)..\BetterFusion\BetterFusion.props')" />
```

Why this approach:
- Zero changes to any existing BONELAB Fusion `0.2.1` C# files (`LabFusion/src/**` and `BonelabSupport/**`).
- Compiles all `BetterFusion/**/*.cs` sources directly into the single universal `LabFusion.dll` (PCVR + Meta Quest / LemonLoader).
- Works both locally and in GitHub Actions CI where `BetterFusion.CI.props` resolves extracted `References/` assemblies from `GameReferences.zip`.
