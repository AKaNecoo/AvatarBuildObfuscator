# Testing and validation

## 0.9.5-beta.8

The unpacked VPM candidate passed 1268 tests in Gamma and 1268 tests in Linear (29 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 843 checks targeting Win64. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 27 checks targeting Android. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 26 checks targeting iOS. Lighting tests verify that actual animation curves survive stacked layer baking and island moves. Guards include changed opacity, blend mode, layer toggles, UVs, object references and unknown properties.

**Texture coverage.** Paired tests on one saved Windows avatar produced 63 transformed textures across 29 materials, compared with 62 across 28 on 0.9.4. The net growth limit was 0 MiB in both builds. Neither version found a safe static layer bake or local island swap on this avatar. Dedicated fixtures cover those paths, including reloading a bundle with two materials sharing one composite.

Two separate comparisons measured exact top-mip matches across five builds per version, using ten pairings of the same five builds.

- In a controlled replay with 49 corresponding outputs and materials rebound to standard lilToon, 154 of 490 comparisons matched on 0.9.4 and 145 on this build. Both used the same five fixed seeds. This is a shader substitution test.
- In randomized full builds, 539 of 680 comparisons matched on 0.9.4 and 537 on this build. The 68 sampled textures were matched by unambiguous renderer and material-slot use. The sample includes unchanged textures and excludes property blocks and ambiguous bindings. Neither measure establishes how difficult it is to recover an individual asset.

**Timing.** One warm-up per version preceded five alternating pairs of local SDK Test builds. The table reports medians and ranges. The last column is the median of the five per-pair percentage changes. Times overlap and exclude network upload.

| Windows SDK Test | 0.9.4 | 0.9.5-beta.8 | Paired change |
|---|---:|---:|---:|
| ABO (s) | 17.670 (17.510–18.341) | 17.341 (17.247–18.439) | -1.46% |
| NDMF (s) | 48.107 (46.616–49.175) | 47.316 (46.236–49.191) | -0.81% |
| Packaging (s) | 62.823 (60.928–64.893) | 63.048 (62.568–71.347) | +3.48% |
| Local build (s) | 120.341 (118.893–123.158) | 120.626 (119.690–130.949) | +1.46% |
| Local bundle (MiB) | 90.347 (90.313–90.403) | 90.347 (90.298–90.399) | +0.01% |
| Peak process working set (MiB) | 6405.930 (6276.328–6453.254) | 6435.543 (6381.727–6609.348) | +2.54% |

The small change in ABO time did not translate into a faster overall build. Hardware load and thermal conditions were not controlled.

**Regression checks.** All 210 sampled silhouette pairs matched, including warm-ups. The largest per-frame mean absolute RGB difference was 0.226/255. Both versions retained 298 BlendShapes with no unresolved shape bindings or invalid viseme or eyelid references. Both had 33 unresolved float bindings, two texture slot differences on reload and two texture format estimation errors. The first scene dirty event came from an upstream animation pass. All 12,004 checked files in the fixture's model and package directories retained their hashes.

The Unity 6 Inspector fixture logged one known TextCore font atlas assertion in each color space. The three language checks passed. Mobile checks used editor targets. No live delivery account, upload or VRChat client was involved.

## 0.9.5-beta.7

The unpacked VPM candidate passed 306 tests in Linear (9 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 215 checks targeting Win64. Reference tests exercise cyclic animation graphs, late textures, material and menu edits during callbacks, dirty subassets sharing one file and repeated SDK completion.

## 0.9.5-beta.6

The unpacked VPM candidate passed 277 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 150 checks targeting Win64. Import cases cover empty batches, deferred discovery, mixed texture and audio graphs, native copies and late generated inputs. Counts establish which work was skipped, not a guaranteed build-time reduction. On 2022.3 the initial lookup missed the first copied asset before a refresh. The eight-icon fixture now requires one refresh and exactly eight reads. On Unity 6 the same fixture requires eight reads without a refresh.

## 0.9.5-beta.5

The unpacked VPM candidate passed 315 tests in Gamma and 315 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 310 checks targeting Win64. Repeat fixtures use fixed seeds with independent, masked, uniform, symmetric and compressed images. The checks distinguish exact matches from whole-image flips or offsets and local island edits. A different layout alone does not prevent matching or reuse. An early single-axis main-map reflection changed filtered colors despite exact mip texels. The released path disallows it. Main and independent sublayer tests render a DXT5 pattern over repeat seams at four scales with a three-step channel tolerance.

## 0.9.5-beta.4

The unpacked VPM candidate passed 295 tests in Gamma and 295 tests in Linear (4 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 138 checks targeting Win64. Patch cases cover both axes, obstructions, wrap boundaries, shared masks and coarse mip conflicts. Windows bundle fixtures compare DXT5 and RGBA32 payloads after reload.

## 0.9.5-beta.3

The unpacked VPM candidate passed 342 tests in Linear (4 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 144 checks targeting Win64. Sampling checks use the standard Poiyomi Toon 10.0.27 shader in Unity 6 and 10.0.33 in Unity 2022.3. Fixtures cover lighting curves, mixed slots, property blocks, emission strength, pan, material swaps and lock flags. Flag checks do not exercise the full Thry locking process.

## 0.9.5-beta.2

The unpacked VPM candidate passed 250 tests in Gamma and 250 tests in Linear (4 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 198 checks targeting Win64. Shared layer checks cover different inputs, ordering and opacity, inactive users, exclusions, extra references, budgets and SDK reattachment. The Windows bundle fixture checks that two materials share one composite and both original layer signatures are absent.

## 0.9.5-beta.1

The unpacked VPM candidate passed 233 tests in Gamma and 233 tests in Linear (4 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 145 checks targeting Win64. Static layer fixtures cover ordered blending, unsupported inputs, rollback, rendered output and serialized layer references.

## 0.9.4

The release uses the code, defaults, shaders and asset GUIDs tested in [0.9.4-beta.6](#094-beta6). Only the version and release URLs changed in the package. A basic VRChat client smoke test was reported before release. The editor checks below cover mobile build targets and simulated delivery accounts. They do not establish device compatibility or verify a live handoff.

## 0.9.4-beta.6

The unpacked VPM candidate passed 1152 tests in Gamma and 1152 tests in Linear (29 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 580 checks targeting Win64. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 27 checks targeting Android. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 26 checks targeting iOS. Cancellation tests simulate requests at each boundary from zero through four completed builds and an external change during cancellation. They check temporary copy disposal, report isolation and source verification. The editor button itself requires interactive testing.

The Unity 6 Inspector fixture logged the same TextCore font atlas assertion seen in prior runs, once per color space. Inspector and report checks passed in all three languages.

Shared texture cases cover independent layers, linked masks, exclusions, shared offsets and a batch above the work budget. Android and iOS checks used editor targets and texture imports. They do not establish device support.

A local Windows SDK Test build of a saved avatar copy used Aggressive mode, both MMD switches off and a 0 MiB net growth limit. Joint accounting restored seven rotations that the initial per-material calculation skipped. The final candidate and 0.9.3 both processed 62 textures across 28 materials. The measured change in known texture payload was −10,485,880 bytes for each. The local bundles were 94,768,447 and 94,758,269 bytes, respectively. These single runs cannot establish a speed or download-size trend.

Across 35 paired samples, silhouette masks matched. The largest per-frame mean absolute RGB difference was 0.226/255. The frame with the largest difference also varied in older runs. Both builds had 298 BlendShapes, no unresolved shape bindings and no invalid viseme or eyelid references. Both retained 33 unresolved float bindings, two texture slot differences on reload and two texture format estimation errors. The first scene dirty event in both runs was an upstream animation pass. All 12,004 files checked under the fixture’s model and package directories retained their hashes. No upload or live delivery account was involved.

## 0.9.4-beta.5

The unpacked VPM candidate passed 155 tests in Linear (5 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 85 checks targeting Win64. Diagnosis fixtures cover option groups, skipped trials, inadequate samples and paired NDMF comparisons on temporary objects. Client behavior still needs in-game checks.

## 0.9.4-beta.4

The unpacked VPM candidate passed 215 tests in Linear (4 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 58 checks targeting Win64. Preflight fixtures use synthetic values for account changes, sign-out and changes between repaint and click. Other checks cover Unicode, stale IDs, local settings, disclosure and Play or batch restrictions. These tests do not verify live login or upload.

## 0.9.4-beta.3

The unpacked VPM candidate passed 140 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 99 checks targeting Win64. Synthetic cases cover missing, duplicate, malformed and conflicting labels across the hierarchy and materials, local history selection and report privacy. No live account was used for a delivery or upload.

## 0.9.4-beta.2

The unpacked VPM candidate passed 295 tests in Linear (8 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 24 checks targeting Win64. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 27 checks targeting Android. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 26 checks targeting iOS. The platform suite checks the active editor target separately from injected combinations of host, target, graphics API and render pipeline. Importer tests inspect mip counts, streaming and native formats. No phone, headset or VRChat client was used. The 2022.3 editor imported RGBA32 and ASTC 6×6 on both mobile targets and ETC2 RGBA8 on Android. All retained six mip levels and streaming.

## 0.9.4-beta.1

The unpacked VPM candidate passed 353 tests in Linear (7 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Unity 2022.3.22f1 with Avatar SDK 3.10.7 passed 291 checks targeting Win64. Tests cover retained and detached inputs, shared outputs, zero and exact limits, references from other assets, grouped changes, local presets and interactions between the three texture passes.

## 0.9.3

The release uses the code, defaults, shaders and asset GUIDs tested in [0.9.3-beta.10](#093-beta10). Only the package version and release URLs changed. A basic VRChat client smoke test was reported before promotion. Coverage of individual worlds, devices and features was not established.

## 0.9.3-beta.10

The unpacked VPM candidate passed 1070 tests in Gamma and 1070 tests in Linear (28 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The full suite includes indexed animation on shared mesh users, structure switch defaults and migrations, synchronized shape cancellation, constant baking, accessory comparisons, sparse skinning, controller playback and MMD path protection. The 2022.3 check is a reference compile only.

### Whole-avatar comparison with 0.9.2

One authorized Windows avatar was built locally with SDK Test callbacks. Both configurations used Aggressive mode with per-build randomization, three texture experiments and both synchronized and proportional shape merging. The two MMD options were off. The candidate also enabled the six new structure experiments. No accessory shape selections were added. Two warm-ups preceded five alternating pairs.

- Each candidate bundle held 298 independently addressable BlendShapes, down from 299. One proportional group removed two curve bindings. Between 1,492 and 1,516 Animator state slots changed occupants per measured candidate. This counts order changes, not layout moves.
- Both versions retained 98 mesh instances and 1,295 bone table entries. This avatar provided no qualifying constant drives, accessory merges or palette reductions. Those paths were exercised by focused fixtures.
- All 12 bundles reloaded. The 210 paired frame samples had identical silhouettes. Color was close but varied between runs, including repeats of the same version. The largest mean absolute RGB difference across visible pixels was 0.226 on a 0–255 scale.
- Both configurations had 33 unresolved animation bindings, none targeting BlendShapes, two texture-slot differences on reload and two texture-format estimation errors from Avatar Optimizer. Neither introduced a missing lip-sync or eyelid reference.
- Both versions marked the isolated scene dirty. On all ten measured runs, the first recorded dirty event came from an upstream animation generator registering an Animator layer with Undo. The source component and mesh inventory stayed unchanged. The original project’s asset, package and project settings files matched their pre-test hashes. Each color-space run also logged one known Unity TextCore font-atlas assertion.

| Median across five measured builds | 0.9.2 | 0.9.3-beta.10 |
|---|---:|---:|
| Tracked ABO time | 24.84 s | 25.43 s |
| Local build time | 181.96 s | 183.68 s |
| Local bundle | 90.338 MiB | 90.352 MiB |

The machine had concurrent graphics workloads, and the candidate enabled additional features. These figures describe the sampled builds only. The local timings exclude network transfer, editor startup and post-build sampling. See the [0.9.3 release entry](#093) for the separate client check.

## 0.9.3-beta.9

The unpacked VPM candidate passed 522 tests in Linear (7 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Checks cover complete and partial accessory selections, built-in face contracts, external bindings and NDMF comparison. The two MMD switches remain off by default. Custom world bindings require client testing.

## 0.9.3-beta.8

The unpacked VPM candidate passed 349 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Controller tests cover sampled poses and state priority, persistent sources, synced layers, overrides, repeated seeds, ambiguous graphs and late SDK copies. These fixtures do not exercise every external controller.

## 0.9.3-beta.7

The unpacked VPM candidate passed 274 tests in Linear (7 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Bone table fixtures cover compaction with and without shuffling, sparse indices, shared renderers, mesh swaps and protected users. Explicit zero-weight indices are checked directly because Unity may normalize imported weights.

## 0.9.3-beta.6

The unpacked VPM candidate passed 239 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Tests cover variable-length weights, multiple poses, bone permutation, differing bind poses, animation references, invalid inputs and a rejected save. Comparison checks also inject damaged skinning data.

## 0.9.3-beta.5

The unpacked VPM candidate passed 202 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Rigid accessory fixtures cover shared inputs, packed vertex data, parent switches and independent animations. The comparison fixtures check registered merges and deliberate geometry or material changes. Results apply to the tested opaque Unlit cases.

## 0.9.3-beta.4

The constant-drive suite covers multi-frame interpolation, default weights, shared clips, timing, events and exclusions for facial or unverified drives. Runtime and external inputs still need manual testing.

## 0.9.3-beta.3

The unpacked VPM candidate passed 256 tests in Linear (5 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Checks cover exact and partial cancellation, normal and tangent residuals, clip length, events, transitions and insufficient timing evidence.

## 0.9.3-beta.2

The unpacked VPM candidate passed 256 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Checks include three-key curves and intermediate poses, the upper limit, ratios that match only after rounding, mismatched tangents, and independent clips. The opt-in remains off by default.

## 0.9.3-beta.1

The unpacked VPM candidate passed 312 tests in Linear (6 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Multi-frame checks compare positions, normals and tangents at the original and intermediate weights. They also cover differing end weights, excessive frame counts and proportional groups. No client upload was performed.

## 0.9.2

The stable package matches 0.9.2-beta.10 in code, default settings, shaders and Unity asset GUIDs. Only the version and two release URLs in `package.json` changed. The Unity and performance results below apply to beta.10. The stable package was checked separately with the Python, .NET and archive tests.

The unpacked beta.10 VPM candidate passed 868 tests in Gamma and 868 tests in Linear (27 suites per color space) in Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The reference checks combine dense float curves, object curves, an event and a skinned renderer. The SDK save fixture reloads three distinct files and checks that an unrelated dirty source material was not saved.

The Inspector pre-check logged one known Unity TextCore font atlas assertion in each color space. The three language checks completed. The package also compiled against Unity 2022.3.22f1 API references using the SDK and NDMF assemblies from the Unity 6 fixture. The compiler reported 17 CS0649 warnings for fields populated by deserialization and no errors. This was a compile-only check. No Unity 2022.3 Editor or client session was run for this release.

### Performance against 0.9.1

**Local avatar builds**

A separate Windows x64 project in Linear color space used the same saved avatar, Conservative mode, per-build randomization and all three texture experiments. Each build started a new Editor process with the project caches retained. After one warm-up per version, five pairs alternated which version ran first. Times start with the local SDK build request and exclude launching the Editor, initial project import, validation probes, archive reload and network upload. The table shows medians (minimum–maximum). The last column computes the percentage change within each pair first. Negative values indicate less time, memory or space.

| Measurement | 0.9.1 | 0.9.2-beta.10 | Paired change, % |
| --- | ---: | ---: | ---: |
| ABO tracked stages, s | 19.07 (18.90 to 20.67) | 16.84 (16.79 to 17.11) | -11.7 (-17.9 to -10.0) |
| Import preparation, s | 8.15 (8.06 to 8.69) | 8.26 (8.21 to 8.33) | 1.0 (-4.2 to 2.6) |
| UV and texture pass, s | 1.25 (1.20 to 1.32) | 0.72 (0.70 to 0.76) | -42.0 (-46.1 to -39.4) |
| SDK output save, s | 2.61 (2.60 to 2.84) | 0.96 (0.95 to 0.96) | -63.5 (-66.2 to -63.2) |
| NDMF callback windows, s | 47.60 (46.54 to 49.89) | 46.87 (46.32 to 46.95) | -1.5 (-5.9 to -0.5) |
| Unity packaging, s | 60.97 (58.78 to 62.50) | 60.97 (59.54 to 61.89) | 0.0 (-3.8 to 5.3) |
| Local build, s | 119.97 (117.07 to 125.02) | 117.63 (116.49 to 118.67) | -2.1 (-5.9 to 1.0) |
| Editor peak working set, GiB | 6.06 (6.03 to 6.24) | 6.06 (6.01 to 6.16) | +0.021 (-3.292 to +1.839) |
| Editor peak private memory, GiB | 8.52 (8.48 to 8.61) | 8.50 (8.49 to 8.60) | -0.3 (-1.3 to 1.4) |
| Bundle size, MiB | 86.708 (86.675 to 86.717) | 86.710 (86.679 to 86.727) | +0.011 (-0.036 to +0.037) |

ABO timings sum its recorded stages. The NDMF callback windows overlap some of those stages and can include other callbacks. Do not add the rows together. Peak memory was sampled every 200 ms for the test Editor, excluding worker processes. This fixture measures the local SDK callbacks and Unity bundle pipeline, with no upload or client run. ABO was faster in all five pairs, but one full build took about 1.2 seconds longer. Import preparation did not improve. These results are specific to this avatar and machine.

All twelve builds reloaded. Each retained 72 skinned renderers, 299 BlendShapes, 53 menus and 149 PhysBones. All 420 camera samples showed visible geometry. The two versions had the same 33 unresolved pre-pack animation bindings, two missing slots on reload and two Avatar Optimizer texture-size warnings logged as errors. These pre-existing differences limit the comparison. No new missing texture slots or shape binding errors appeared. Actual in-client behavior remains unverified.

**Processor only**

A second comparison ran both Editor implementations in one Unity process against an archived render hierarchy with 72 skinned renderers, rebinding compatible materials to stock lilToon and adding synthetic FX curves. It used Aggressive mode with a fixed seed, separate audit and cache directories, and one warm-up per version. Five alternating pairs per workload matched on the checked output signatures and work counts.

| Workload | 0.9.1 median | 0.9.2-beta.10 median | Median paired reduction |
| --- | ---: | ---: | ---: |
| Same input | 1,412 ms | 867 ms | 35.9% |
| One shape weight and one curve endpoint changed | 1,369 ms | 875 ms | 37.6% |

These processor-only timings include analysis and audit output but exclude the SDK, imported file copies and packaging. Median generation-zero collections went from four to two. On the unchanged fixture, the median change in managed heap usage between the start and end of the pass rose from 65.8 to 99.0 MiB. This measures live heap changes, not total allocations or peak memory. The thread allocation counter was unavailable. The two benchmarks answer different questions. Neither measures upload speed or a fresh project import.

<details>
<summary>Earlier versions and validation results</summary>

## 0.9.2-beta.10

See [0.9.2](#092) for this candidate’s validation results and the paired comparison against 0.9.1.

## 0.9.2-beta.9

A separate Unity Editor microbenchmark compared the 0.9.1 block rotation method, the new serial implementation and the bounded parallel implementation on identical synthetic byte arrays. All 72 trials matched byte for byte across DXT1, DXT5, BC4 and BC5 at 2048² and 4096². After two warm-ups, the seven timed trials rotated the execution order. For the 4096² DXT5 mip, median CPU-method wall times were 68.58 ms, 4.95 ms and 1.90 ms respectively. This isolates the block calculation and excludes texture imports, GPU verification and packaging.

The unpacked VPM candidate passed 276 tests across 6 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Block checks compare selector bytes and decoded results across formats, shifts, partial mips and the parallel threshold. The Unity checks also sample GPU output and reload a rotated bundle.

## 0.9.2-beta.8

The unpacked VPM candidate passed 441 tests across 8 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Mesh fixtures check seeded order, multiple streams and submeshes, skin weights and shared bone palettes. The first palette entry remains fixed.

## 0.9.2-beta.7

The unpacked VPM candidate passed 132 tests across 9 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Late-resource fixtures save materials in shared files, then replace references and verify the next callback. Bundle tests include repeated builds with different texture budgets.

## 0.9.2-beta.6

The unpacked VPM candidate passed 262 tests in Gamma and 262 in Linear (6 suites per color space) using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The layout suite checks active index ranges, base vertex offsets and unused vertices. Layer fixtures compare the lookup table with scalar blending, including changing alpha.

## 0.9.2-beta.5

The unpacked VPM candidate passed 400 tests in Gamma and 400 in Linear (8 suites per color space) using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. BC7 tests cover the one-channel tolerance, over-limit changes, block boundaries, partial final windows, readable and unreadable textures, cache hits and repeated inputs.

## 0.9.2-beta.4

The unpacked VPM candidate passed 401 tests across 8 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Fixtures share a lilToon shader across 12 materials in both traversal orders. They check source and copy resolution, property lookup counts, per-slot transforms and mip pixels.

## 0.9.2-beta.3

The unpacked VPM candidate passed 273 tests across 8 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Both modes are tested with eight Animator roots sharing one controller, an object curve and a reference pose. The second build edits the input path and removes the pose to check that no stale analysis carries over.

## 0.9.2-beta.2

The unpacked VPM candidate passed 214 tests across 5 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Cache checks include moved frame deltas, invalid hints, signed zero and odd-sized arrays. The unchanged, edited and disabled paths are checked alongside protected and multi-frame shapes.

## 0.9.2-beta.1

The unpacked VPM candidate passed 209 tests across 6 suites in Linear using Unity 6000.0.67f1 on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The analysis fixture adds an inactive skinned renderer after processor construction. It checks the shape count and audit trace, then checks that the temporary membership arrays were released.

## 0.9.1

The stable package matches 0.9.1-beta.5 in code, defaults, shaders and Unity asset GUIDs. Only the version and two release URLs changed in `package.json`. The Unity results below are from beta.5. The stable build was checked separately with the packaging, Python and .NET tests.

The unpacked beta.5 VPM candidate passed 845 cases in 27 suites per color space (Gamma and Linear) on Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The same Inspector pre-check as beta.1 logged one Unity TextCore font atlas assertion per color space. The three language checks completed. The additional pose checks passed in both modes and verified that the source rig, hierarchy and 72 skinned meshes remained unchanged.

Additional fixtures exercise independent lilToon second and third color layers, two layers sharing one image, conflicting transforms, non-repeating addressing, animated or projected layers, decals and rotation alone. Each positive case checks the compensated image and mip data. The two UV options remain opt-in. VRChat client behavior is unverified.

### Archived rendering hierarchy

The fixture uses a previously built Windows avatar archive with 113 renderers, 91 distinct meshes, 87 materials and 343 populated texture slots. The replay reconstructs the rendering hierarchy in memory. It omits controllers, drivers, SDK processing and upload. Tests compare all three texture experiments off with all three on, using Aggressive mode, a 256 MiB budget and two fixed seeds. Other transformations are disabled. The source archive hash, saved material references and mesh inputs were checked after the trials.

| Shader setup | Observed result |
| --- | --- |
| Original archived shaders without package paths | No texture transformations. Before the fix, a package lookup with an empty path threw an exception. A separate regression verifies that a supported neighbor can still be processed. |
| 62 compatible material copies rebound to stock lilToon 2.4.1 | 49 distinct texture outputs, seven reuses and 42 rotations with an additional shift. Five secondary color slots shifted. Two materials used whole-atlas moves. No local island swap or static layer bake qualified. |

- Each run with stock shaders checked 348,628 compensated GPU sample locations across 553 mip pairs with zero observed channel error. These checks cover texture samples. They do not establish visual equivalence for every shader effect.
- Of 188 distinct Texture2D inputs, 138 remained directly reachable and 140 could be matched directly or by a 180° rotation. Of the 49 outputs, two matched rotation alone and 47 matched neither test. The comparison checks each texture against its own top mip in RGBA8. Half-tile shifts remain reversible. With different seeds, 22 of 49 output images and five of 17 processed main slots were identical.
- The measured texture stage took 0.75 s and 0.69 s on the two enabled runs with stock shaders. These are individual observations on the reconstructed hierarchy. No SDK build time or performance gain can be inferred.
- A Windows LZ4 comparison used only the 49 matched textures, with the same asset paths and GUIDs in each pair. On the final run, both sides reloaded with 93,848,432 bytes of mip data and verified all 553 mip levels byte for byte. Bundle sizes were 30,515,192 and 30,556,819 bytes (+41,627). An earlier pair differed by +31,603 bytes. This subset excludes materials, meshes and unmodified textures. Full-avatar download size and client memory usage remain unmeasured.

## 0.9.1-beta.5

The texture, rendering and bundle checks for this candidate are summarized under [0.9.1](#091).

## 0.9.1-beta.4

The unpacked VPM candidate passed 375 cases in 9 suites per color space (Gamma and Linear) on Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

The sampling-group suite covers static emission maps and masks on two lilToon 2.4.1 layers and four Poiyomi Toon 10.0.27 layers. Each positive fixture checks the visibility of both inputs before comparing the processed image, mip data, texture transforms and original material. Additional fixtures cover a shared mask, sampling exclusions, scope and animated inputs. This does not verify locked Poiyomi variants, custom forks or VRChat client rendering.

## 0.9.1-beta.3

The unpacked VPM candidate passed 231 cases in 6 suites per color space (Gamma and Linear) on Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

Local UV checks use controlled meshes with islands that obstruct both original half splits. New cases exercise a central band and two outer quarters, unchanged regions, repeat seams, source meshes, mismatched coarse mips and shared masks. The independent block decoder checks compressed selectors and verifies that applying a valid swap twice restores the original data. A fallback that moves the whole atlas counts separately. Coverage on other models depends on their UV layouts. VRChat client behavior remains unverified.

## 0.9.1-beta.2

The unpacked VPM candidate passed 153 cases in 5 suites per color space (Gamma and Linear) on Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

The Windows D3D11 package checks cover both directions of a 2× layer size difference, point, bilinear and trilinear filtering, DXT5, mismatched mip chains, repeat edges, varying base alpha, low-opacity layer edges and the no-mip path. The bundle checks search for the original layer bytes, load the saved material and compare it with the original source. These controlled lilToon 2.4.1 fixtures do not measure how many layers will qualify on a given avatar. VRChat client behavior is unverified.

## 0.9.1-beta.1

Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The unpacked VPM package passed 781 cases across 27 suites in each of Gamma and Linear. The pre-suite inspector check logged the known Unity TextCore font atlas assertion once per color space. Tests cover per-mip GPU samples, shared textures, shader transforms, outline maps, ID masks, fur and a local AssetBundle round trip. VRChat client behavior remains unverified for this release.

- Seven new outline checks failed before the sampler fix and passed after it. They cover UV0 and alternate channels, animation, property overrides and three outline variants.
- A local replay applied 62 historical material property sets to the stock lilToon shader on simple single-triangle meshes. With only rotation, 48 unique textures were transformed. With both experiments enabled, 42 of those also shifted. Both runs generated 93,673,656 bytes of texture payload, with seven reuses. This measures generated mip data, not download size or peak memory.
- In that replay, 17 main texture slots qualified. None of their top-level pixel arrays matched rotation alone for the first tested seed. Three of the 17 matched between the first two shifted seeds. Each of three shifted runs checked 487,424 GPU sample locations across mip levels. These counts describe this fixture only. A shift can be undone, and the replay does not cover a full client session.

## 0.9.0

The stable package uses the same code, defaults and Unity asset GUIDs as 0.9.0-beta.11. Only the package version and release URLs changed.

The published beta.11 VPM archive was also tested in a separate copy of a Unity 6000.0.67f1 project on Windows x64 with Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

- Eight SDK test builds across six avatar configurations completed preprocessing, local AssetBundle creation and reload. The primary configuration was tested with ABO disabled, in Conservative mode and in Aggressive mode. Five additional configurations used Aggressive mode.
- Each build sampled FX playback, gesture and viseme parameters, 12 menu toggles and a remote-view parameter setting. All 280 camera samples contained visible geometry. The primary comparison retained the same active renderer counts at each step.
- All eight builds had the same 33 unresolved animation bindings. Two texture slots were absent after reload in all three primary builds, including the control. No additional missing slots were found in the five other builds. These pre-existing differences remain outside the compatibility guarantee.

These local checks do not establish visual identity, live tracking, network synchronization or behavior in every VRChat world. The two MMD obfuscation options remained off.

## 0.9.0-beta.11

Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The unpacked VPM package passed 723 cases across 27 suites in each of Gamma and Linear. The same Unity TextCore font atlas assertion as in beta.10 appeared once in each pre-suite UI check. The new checks cover two-bone meshes, sparse weights, animated bone scales and the mapping of shared bone palettes. A separate 24-case animation check verified that only the selected vertices received non-finite transforms.

## 0.9.0-beta.10

Windows x64, Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The unpacked VPM package passed 721 cases across 27 suites in each of Gamma and Linear, including 46 new cases. A separate pre-suite check of the older accessory panel logged one Unity TextCore font atlas assertion per process while switching languages.

- `GuardValidation.RunProfiles(outputJsonPath)` covers preview, apply, undo and redo, localization, selection limits and settings that must remain local. It checks both values of delivery watermark consent.
- `GuardValidation.RunBindingPaths(outputJsonPath)` compares paths in Conservative and Aggressive modes. Cases cover duplicate paths, nested Animators, inactive objects, preserved subtrees and late lookups after a move, rename or deletion.
- `GuardValidation.RunRepeatBundle(outputJsonPath)` builds a synthetic Avatar through NDMF and the SDK completion callback, writes three LZ4 bundles and reloads them. It checks source references and data, MMD slots and paths, a baked clothing adjustment, local watermark exclusion and independent build fingerprints.

Separate batch Editor processes rendered the profile panel in Simplified Chinese, English and Japanese and applied Quick test via simulated clicks. All three applied the expected switches. The Chinese and Japanese checks each logged a TextCore atlas assertion. Plain IMGUI help boxes drawing the same text without calling ABO reproduced it in both languages. Interactive desktop use remains unverified.

### What survives a repeated build?

The fixture has four input textures. With a 1 MiB budget, the unselected control and a large texture match their sources directly. At 256 MiB, only the control matches directly. Reversing a 180° rotation restores the large texture. The remaining two inputs form a single composite. The independent layer slot is empty. The separate layer bundle test also checks the serialized payload for the original layer signature.

Across the two 256 MiB builds, the sampled object and shape names and the fingerprint changed. **All three output texture payloads could still be matched byte for byte between builds without the source.** These are results for this fixture. Random naming alone does not prevent pixel matching.

### Binding path timings

An isolated comparison replayed a previously built hierarchy with 1,702 transforms. The two implementations produced identical results for every original path. After warm-up, six alternating pairs measured construction and lookup, with five iterations per trial.

| Paths requested | Previous median (range), ms | On demand median (range), ms |
| --- | ---: | ---: |
| 72 renderer paths | 8.15 (7.99–9.11) | 1.95 (1.94–2.06) |
| All 1,702 paths | 10.25 (9.37–11.14) | 4.12 (3.94–4.18) |

The table isolates path handling. Quick test also skips work, so comparing it with Everyday cannot establish an equivalent-output speedup. This run excludes VRChat uploads, in-client behavior, mobile targets and Unity 2022.3.

### Repeating a local build

Five alternating pairs after two warm-up builds used the synthetic repeat fixture. Each build used a separate copy, a fresh random seed and a 256 MiB budget. One member of each pair moved the clothing transform. The local process included NDMF, ABO's SDK completion callback, prefab saving and Windows LZ4 packaging. All 12 bundles reloaded. The times below exclude reload, cleanup and network activity.

| Measurement | Unchanged input, median (range), s | Clothing moved, median (range), s |
| --- | ---: | ---: |
| Local process | 7.23 (6.99–7.78) | 7.29 (7.05–7.66) |
| NDMF including the main ABO pass | 2.03 (1.95–2.27) | 2.04 (1.96–2.14) |
| ABO SDK completion | 1.86 (1.79–1.92) | 1.84 (1.81–1.90) |
| LZ4 packaging | 3.33 (3.05–3.47) | 3.20 (3.09–3.59) |

Saving generated resources during SDK completion took a median 1.46 s across the ten measured runs. This small fixture does not predict a full Avatar's build or upload time.

## 0.9.0-beta.9

The unpacked VPM package passed 675 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The 24 suites include 47 new cases and the existing shader suite.

- `GuardValidation.RunTextureBudget(outputJsonPath)` covers 46 cases. Six check streaming input isolation, the number of textures passed to the asset saver and source request preservation. Inputs include a texture shared across shader and mesh paths, distinct textures with the same name, exclusions, asymmetric sampling settings, compressed blocks and a budget filled exactly to its limit. Oversized groups must leave the original sampling intact and allow a smaller group to proceed. A forced UV write failure after two material writes checks restoration of both references and transforms. Packed and multi-stream meshes retain every byte outside UV0. Mesh swap tests include known and unresolved targets.
- `GuardValidation.RunRotationBundle(outputJsonPath)` builds a synthetic Windows Avatar through NDMF and the SDK completion callback. A lilToon material and an Unlit material reference one rotated texture after the LZ4 bundle reload. Only the Unlit mesh changes UVs. The test checks the mip payload, streaming, format and original inputs.
- `GuardValidation.RunShaders(outputJsonPath)` exercises the existing 66 shader checks. Installed versions for this run were lilToon 2.4.1, Poiyomi 10.0.27, NonToon 0.3.0 with Shader Core 0.3.0, and UnlitWF 2.14.0 with TexturePack 1.3.0.

### Texture size checks

A controlled 512×512 RGBA32 fixture with a full mip chain used one texture on both lilToon and built-in Unlit. The Windows LZ4 bundle reloaded two rotated textures on beta.8 and one on beta.9. Their combined mip payload fell from 2,796,200 to 1,398,100 bytes. The test bundle went from 3.33 to 2.00 MiB. This small synthetic case deliberately emphasizes sharing. Bundle bytes also vary between builds.

An offline replay copied 62 historical material property sets onto stock lilToon materials with simple test geometry and asset renaming off. The generated texture byte count matched an independent sum over the new texture objects referenced after processing.

| Budget | Materials transformed | Unique rotations | Reuses | Groups skipped for budget | Generated MiB |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 1 | 1 | 0 | 24 | 0.33 |
| 16 | 5 | 10 | 0 | 22 | 15.67 |
| 256 | 20 | 48 | 7 | 0 | 89.33 |

At 1 MiB, staging streaming inputs on demand reduced the number of new texture objects referenced by these materials from 111 in an intermediate build to 1. The overall payload of the textures in use stayed at 202,043,128 bytes. These figures apply to the replay and do not measure peak memory, client VRAM or a complete avatar download.

The separate multilingual Inspector check logged the known TextCore font-atlas assertion before the suites in both runs (see beta.5). The new tests reported no such assertion. This version was not tested in Unity 2022.3, on mobile targets or in the VRChat client.

## 0.9.0-beta.8

The unpacked VPM package passed 562 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The 87 new cases cover shape processing and a bundle reload.
- `GuardValidation.RunShapeFrames(outputJsonPath)` covers 86 cases including fixed weights at and between frames, position, normal and tangent deltas, animated shapes alongside baked ones, and synchronized multi-frame groups. Proportional cases exercise 2:1 and 4:1 drives, mixed groups, multiple clips, preview sampling and older presets. A single differing key, missing binding, unsafe cubic segment or unsupported driver must keep a proportional pair separate.
- `GuardValidation.RunShapeFrameBundle(outputJsonPath)` processes a synthetic Avatar through NDMF and the SDK completion callback. A fixed three-frame shape and two animated shapes become one live shape. The test reloads a Windows AssetBundle and compares the initial pose and seven animation samples against the original. It also checks the source mesh and clip.
- An earlier local Avatar build contained 299 standard single-frame shapes and no multi-frame ones. A separate replay used three of its meshes (34,380, 14,691 and 9,939 vertices) with **constructed frame weights and animation curves**. Across 54 pose comparisons the largest vertex deviation was below 0.000008 mesh units. Normals and tangents matched. This tests the transformation on existing geometry. It does not measure how many original drives qualify.

The separate multilingual accessory Inspector check still triggers the Unity TextCore font-atlas assertion described under beta.5. It occurred before the test suites in both runs. Neither shape suite reported that assertion. Unity 2022.3, mobile targets, live external drivers and the VRChat client were not tested for this version.

## 0.9.0-beta.7

The unpacked VPM package passed 475 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The tests use the built-in render pipeline and lilToon 2.4.1.

- `GuardValidation.RunIslandLayout(outputJsonPath)` covers 61 cases. These include local swaps in both directions, full wraps, seams, conflicting mip tails, extra mesh consumers, shared materials, exclusions, swaps and property blocks. Eighteen GPU checks compare every texel at every level across six formats. Seven rendered comparisons cover cutout and transparent shaders, DXT5, a crossing triangle and distant sampling. The maximum permitted channel difference in the rendered tests is two 8-bit steps.
- `GuardValidation.RunIslandBundle(outputJsonPath)` builds a synthetic Windows Avatar through NDMF and the SDK completion callback. It reloads a local AssetBundle and checks the UV stream, DXT5 payload, format, streaming flag and mip count. The test also checks that the source mesh, material and texture remain unchanged.
- The .NET suite adds 920 checks for BC block permutations, including very small and rectangular mips, endpoint and selector identity, and byte-for-byte round trips.
- An additional offline replay used meshes and material properties from an earlier local build on standard lilToon materials. **Two materials used whole-texture wraps. None qualified for a local swap.** The four affected renderers used five textures. The maximum channel difference was below 0.015/255 across 855,630 bilinear samples at triangle interiors over the mip chain. Their combined raw texture payload stayed at 9,087,752 bytes. This does not measure VRCA download size, final rendering in VRChat or typical coverage.

The separate multilingual accessory Inspector check still hits the Unity TextCore font-atlas assertion documented under beta.5. The island suites reported no such assertion. Unity 2022.3, mobile targets and the VRChat client were not tested for this version.

## 0.9.0-beta.6

The unpacked VPM package passed 413 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The new tests use lilToon 2.4.1 in the built-in render pipeline.

- `GuardValidation.RunStaticLayers(outputJsonPath)` covers 48 cases including selection, shared materials, exclusions, animated colors, swaps, ambiguous paths, alpha edges, low mips, compressed inputs, a late reference and simultaneous UV rotation. Nine rendered comparisons require a visibly active layer in the control and a maximum output difference of three 8-bit steps.
- `GuardValidation.RunLayerBundle(outputJsonPath)` builds a synthetic Windows Avatar with NDMF, runs the SDK completion callback and reloads an uncompressed AssetBundle. It checks the combined texture, disabled layer and cleared slot. It also looks for a 128-byte pixel sequence from the overlay and from the output. The composite sequence must exist and the separate overlay sequence must be absent. This fixture cannot establish absence of all possible transformed copies.
- A local replay of 87 materials from an earlier build used ten populated layer slots. All ten had dimensions different from their bases. **None qualified for baking.** Other reasons included masks, a second active layer, decal settings, alternate UVs and multiply blending.

Both runs also logged the known Unity TextCore assertion while drawing the accessory Inspector in the separate multilingual batch check (see beta.5 below). The layer suites had no native errors. These checks do not cover VRChat client behavior, Unity 2022.3 or mobile builds.

## 0.9.0-beta.5

The unpacked VPM ZIP passed 364 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

`GuardValidation.RunCache(outputJsonPath)` adds 15 cases in private test folders. They cover changed and removed deltas, normals, tangents, multi-frame and protected shapes, fresh fingerprints, edits to the lowest mip, shader and importer changes, BC7 decisions, slot replacement, corrupt records, disabling and clearing. Target separation uses simulated cache keys. Android and iOS builds were not tested.

A separate restart test used two Editor processes. After moving one delta, 13 current vertex hints and one BC7 rejection were reused. The changed shape was rescanned and the build fingerprint changed. The cache panel preserved component serialization in separate Chinese, English and Japanese sessions. Rendering all three languages in rapid succession in batch mode triggered a Unity TextCore font atlas assertion. A plain Editor window drawing the same strings reproduced it without calling ABO.

### Processor timings

Five workloads ran in one Linear Editor session. Each used two warm-ups and eight measured rounds, rotating the order of four configurations. Times cover ABO settings and processor execution with the audit off. Cold means an empty ABO cache in an already running Editor. Values are median milliseconds (minimum–maximum).

| Workload | beta.4 | beta.5 disabled | beta.5 cold | beta.5 warm |
| --- | ---: | ---: | ---: | ---: |
| Sparse, 63 fixed | 35.88 (34.96–38.63) | 9.15 (8.66–10.88) | 10.85 (10.40–18.29) | 3.75 (3.16–14.30) |
| One shape moved | 34.96 (34.04–35.77) | 8.91 (8.55–10.10) | 10.84 (10.07–23.98) | 4.42 (4.22–6.60) |
| First vertex changed | 2.67 (2.55–2.89) | 2.32 (2.14–2.59) | 2.31 (2.09–10.06) | 2.30 (2.17–2.58) |
| Sparse, 63 retained | 41.68 (40.68–52.50) | 15.21 (14.36–16.38) | 17.02 (16.25–27.87) | 9.40 (8.70–9.80) |
| Ten lilToon slots | 193.76 (189.47–201.29) | 203.85 (193.51–350.22) | 209.60 (203.47–381.33) | 162.96 (149.16–169.18) |

The mesh fixtures used 50,000 vertices, 64 synthetic shapes and one empty shape. Passing deltas by read-only reference also sped up the uncached scan. First-vertex changes required no cache lookup. The texture fixture replayed ten previously built layer inputs on lilToon 2.4.1 materials. Five slots rotated in every configuration. Two distinct rejected BC7 inputs avoided recompression on repeat builds. The first run incurred extra work, and cache hits still require reading the source mips.

These measurements exclude NDMF orchestration, SDK packing, upload and VRChat client behavior. No Unity 2022.3 or in-game timing is inferred.

## 0.9.0-beta.4

The unpacked VPM ZIP passed 349 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

- `GuardValidation.RunDelivery(outputJsonPath)` covers 20 cases including opt-in, no account access on skipped paths, creator selection, independent notice and fingerprint settings, an account switch, copied and retained materials, report and preset isolation, partial records, conflicts and all three UI languages.
- `GuardValidation.RunBundleRoundTrip(outputJsonPath)` reloads three local Windows AssetBundles. Two ordinary local builds with delivery enabled contained no new account labels. A simulated publish pass using a synthetic display name preserved both hierarchy labels and material tags after reload.
- A separate isolated check supplied method metadata from the installed SDK to the upload classifier. It checked single- and multi-platform upload frames, local calls with a stale Publish flag, execution context propagation across an await, one-time use and a change to Test. The preview was exercised in all three languages.

These checks used synthetic identities and simulated upload context. No real avatar was uploaded. Live account switching, the full SDK publish path, actual multi-platform delivery, VRChat client behavior and Unity 2022.3 remain unverified. If a future SDK changes the upload call path, ABO may skip the mark.

## 0.9.0-beta.3

The unpacked VPM ZIP passed 328 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The shader fixtures used lilToon 2.4.1 and the standard Poiyomi Toon 10.0.27 shader.

Run `GuardValidation.RunBuildReuse(outputJsonPath)` with the shader fixtures below. Its 15 cases cover shared clips under different animator roots, edits between builds, repeated material slots, inactive users, overrides, swaps, exclusions and BC7 quality fallback. The material reference suite also checks two materials that share a shader but have different tags, render queues and mask offsets.

### Timing comparison with beta.2

Each row used two warm-up pairs and ten measured pairs in one Linear Editor session, alternating which version ran first. Times in milliseconds cover settings construction and the ABO processor on synthetic lilToon inputs. Each cell gives the median and the observed minimum–maximum. The two versions agreed on output counts and the source material stayed unchanged.

| Input | beta.2 (ms) | beta.3 (ms) | Faster pairs |
| --- | ---: | ---: | ---: |
| 41 materials, 1 clip | 96.76 (93.47–101.44) | 84.32 (73.07–97.52) | 9/10 |
| 41 materials, 1 clip, UV rotation | 38.21 (37.25–42.34) | 36.73 (34.44–55.29) | 6/10 |
| 81 materials, 12 clips | 177.95 (157.69–207.61) | 113.86 (107.36–124.04) | 10/10 |
| 81 materials, 12 clips, UV rotation | 205.61 (186.71–216.73) | 76.96 (73.18–100.45) | 10/10 |
| 1 shared material, 1 clip, UV rotation | 5.94 (5.74–21.59) | 4.77 (4.39–5.94) | 10/10 |

The single-clip inputs used 40 animated child renderers. The 12-clip inputs used 80, each with a material color curve in every clip. Auditing was off. Asset renaming was on for the two rows without rotation and off for the rotation rows. Compare versions within a row. The smaller rotation workload showed substantial overlap.

These timings exclude the full NDMF pipeline, SDK packaging and upload. Peak memory, Unity 2022.3, mobile platforms, Thry upload locking and VRChat client behavior were not measured in this run.

## 0.9.0-beta.2

The unpacked VPM ZIP passed 313 Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

The 22 new sampling cases used lilToon 2.4.1 and the standard Poiyomi Toon 10.0.27 shader in the Built-in Render Pipeline. A textured emission mask kept lilToon's main sampling unchanged while the second or third layer rotated. Poiyomi detail and alpha slots could reuse one rotated texture despite stochastic sampling on the main texture. Checks covered every mip, texture scale and offset, source materials, shared references and rendered frames. Separate controls covered decals, animated coordinates, scrolling, non-default projections, property overrides and the optimizer lock flag.

To reproduce the sampling checks, install both shaders and call `GuardValidation.RunSamplingGroups(outputJsonPath)` as described below. The lock flag test does not run the Thry upload callback. These results do not cover Unity 2022.3, mobile builds, a full avatar upload or the VRChat client.

## 0.9.0-beta.1

The unpacked VPM ZIP passed 291 synthetic Editor cases in each of Gamma and Linear on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

Material checks caught missing `_ReflectionColorTex` and `_MatCapBlendMask` references even when a different material slot was removed. They distinguished an added slot, an empty slot, an added texture and shader or render queue changes. A shader copied and renamed by ABO retained its original identity for comparison.

A separate test compared 87 materials from an earlier Windows bundle with their in-memory copies. The 343 populated texture slots produced no differences before injection. Removing one assigned texture from each of 77 copied materials produced 77 findings at the expected slots and properties. The original references were unchanged. This exercised the material checker independently of a full avatar build.

A hidden renderer changed color while retaining its material references. The heatmap detected that difference, a per-slot property override and a missing material. Threshold tests covered equality, alpha-only changes, blank frames and exclusion of marker overlays. Window checks in all three languages exercised renderer selection, pose changes, the heatmap toggle, thresholds, issue selection and cleanup.

Pixel comparisons are specific to a view and render time. These tests did not establish visual equivalence across shaders, viewpoints or platforms. Unity 2022.3, mobile builds, the complete source project and VRChat client behavior were not retested.

## 0.8.9

A VRChat client smoke test of 0.8.9-beta.10 found no issues with the avatar functions tested while MMD obfuscation was disabled. This check did not cover configurations with MMD obfuscation enabled.

The stable package uses the same code, defaults and Unity asset GUIDs as 0.8.9-beta.10. Only the package version and release URLs changed. The Editor and bundle results below apply to that code. Unity tests were not repeated for the version change.

## 0.8.9-beta.10

The unpacked VPM ZIP passed all 286 synthetic Editor cases in each of Gamma and Linear on Windows x64 with Unity 6000.0.67f1, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

The texture audit distinguished shared slots from distinct textures with the same name. Rotating an 8×8 RGBA32 texture with four mip levels kept the estimate unchanged when it replaced the input. When a menu icon still needed the unrotated image, the estimate grew by 340 bytes. An unreadable 8×8 DXT1 texture with four levels counted as 56 bytes. Tests also covered unknown sizes, disabled audits, refreshed snapshots and a late menu texture that added 128 bytes before SDK completion with no further growth during the pass.

Window checks in all three languages covered eight filters, four stage comparisons, search, empty results, switching views and reports without texture snapshots. Both modes produced Windows test bundles that reopened successfully. The size reader matched the file lengths and rejected missing files and manifests. Separate checks used two existing local files to exercise the size display and reset. The native file picker was not automated.

A separate fixture reused 87 distinct materials from an earlier Windows bundle. Counting their saved texture slots independently gave 343 references to 193 textures. The report matched those counts and flagged five textures without estimates. Assigning the same materials to a second renderer left the reference count and the estimated bytes unchanged.

These checks cover estimates and local file lengths. Actual GPU residency, client downloads and in-game behavior remain unverified. The full source project, Unity 2022.3 and mobile builds were not retested.

## 0.8.9-beta.9

All 280 synthetic Editor cases passed in each of Linear and Gamma on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Both runs used the unpacked local VPM ZIP.

The dependency tests followed a shared clip under different Animator roots, read SDK fields before shuffling, and checked the input actions for renaming, retention, baking, zero-weight removal, empty shapes and synchronized merging. They also covered proxy clips, mesh swaps, ambiguous paths, an empty same-name sibling, unknown drivers, manual rules and MMD hints with protection off. SDK completion preserved the input records without duplicating them. Disabling the audit left the deterministic shape name unchanged and collected no traces.

Window checks exercised all nine filters in three languages, search by clip, root and path, empty results, selection after a language change and loading an older report. A separate lookup test included active and inactive scene components. The full Play and package-update workflows were not repeated.

A reconstruction from a prior Windows bundle matched all 299 input shape names and slot indices across 72 skinned renderers, including eight selected accessory names. The reconstruction lacked the original materials and full controller graph. The animation references were tested with synthetic clips. Unity 2022.3, the complete source project and VRChat client behavior were not retested.

## 0.8.9-beta.8

All 272 synthetic Editor cases passed in each of Linear and Gamma on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Gamma used the unpacked local VPM ZIP.

Accessory tests covered exact names on shared meshes, copied animation curves, manual preservation, SDK facial targets, proxy clips, animated mesh swaps, stale references, duplicate paths and subtree modes. An NDMF comparison checked the selected binding on the build copy and the original mesh and settings after cleanup. Simulated IMGUI clicks in all three languages selected and cleared a shape, added a blank entry and removed it without changing the first selection.

In a separate reconstruction from a Windows bundle, Aggressive renamed all eight selected names across two accessories. Conservative renamed none. Both retained the accessory weights and all 259 input names on the Body mesh in this fixture. Each mode passed 114 initial and shape samples. The full original controller graph and materials were absent. The synthetic tests supply the animation evidence. Unity 2022.3, the complete source project and VRChat world behavior were not tested for this release.

## 0.8.9-beta.7

All 267 synthetic Editor cases passed in each of Gamma and Linear on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Linear used the unpacked local VPM ZIP.

A triangle with one corner displaced by 0.5 units produced a peak marker within two pixels of the expected horizontal coordinate in each 512 × 512 preview. Additional cases covered a normal-only change, a hidden BlendShape, shuffled indices, bone selection, and rejection of issues from another session. The three-language window check exercised material and geometry filters, temporary object selection, and preview cleanup. All three posed images differed from the initial frame, and returning to the initial view reproduced it.

In a reconstructed Windows rig, both modes again checked 53 assigned Human slots, 72 skinned meshes and 330 samples with no reported issues. This fixture omitted the original materials and full controller graph. The preview illustrates sampled geometry. It does not check the appearance of every shader, every animation state or the VRChat client. Unity 2022.3 and the complete source project were not retested.

## 0.8.9-beta.6

All 263 synthetic Editor cases passed in each of Linear and Gamma on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Gamma used the unpacked local VPM ZIP.

The comparison tests covered both modes with pose sampling on and off, pose restoration, an intentionally altered bind pose, a missing Humanoid Avatar, an empty submesh, missing geometry and custom mask paths. The SDK muscle mask's inactive sample paths were counted separately. A custom mask with the same name still reported unresolved active and inactive paths. Window checks covered all three languages, both preview images and cleanup on target change.

A separate fixture reconstructed a Humanoid hierarchy and 72 skinned meshes from a prior Windows bundle. Each mode checked 53 assigned Human slots and 795,429 input vertices. The 330 mesh samples comprised 72 initial meshes, 42 shape samples and 216 posed meshes across the torso, arms and legs. Maximum measured position and normal differences were below 0.000001. Reusing the mesh buffers produced identical results apart from the timestamp. The original rig, mesh references and hierarchy were unchanged.

This fixture had no source files to hash and omitted the original materials, full controller graph and project plugins. Unity 2022.3, the complete source project, upload time and VRChat client behavior were not retested.

## 0.8.9-beta.5

All 254 synthetic Editor cases passed in each of Gamma and Linear on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. Linear used the unpacked local VPM ZIP. Only the bundled README changed after that run. Both modes covered nested namesakes, protected bones and accessories, duplicate paths, disabled bone renaming, animation bindings and MMD path preservation. The report window checks covered 11 new retention reasons in all three languages.

A separate test reconstructed a rig from an earlier Windows bundle. Some accessories had the same names as the bound spine, chest and head. With the same hierarchy and settings, both modes produced these counts.

| Rig fixture | Humanoid rebuild | Objects renamed | Objects retained |
| --- | --- | ---: | ---: |
| 0.8.9-beta.4 | Fell back to the original Avatar | 367 | 1,335 |
| 0.8.9-beta.5 | Passed | 1,652 | 50 |

The 50 retained objects comprised 43 on MMD paths and seven covered by reserved-name or path-separator rules. After the rebuilt rig was saved and reloaded from a new Windows AssetBundle, all 53 bound Human slots, scale and skinning references matched. Reattaching the same 72 meshes and sampling five poses produced no measured difference in transform matrices or the positions of 795,429 baked vertices per pose.

These counts describe rename decisions on a reconstructed hierarchy. The test excludes the full source project, its complete animation and plugin graph, Unity 2022.3, client behavior and upload time.

## 0.8.9-beta.4

All 242 synthetic Editor cases passed in each of Linear and Gamma on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The Gamma run used the unpacked local VPM ZIP. Both modes passed the Windows AssetBundle reload check with an NDMF-saved Crunch texture, shared material masks, a menu icon, Animator audio and synchronized BlendShapes.

The 18 new cases cover DXT1 and DXT5 Crunch copies, shared references, repeated SDK completion and preservation of dirty, mixed, foreign, unreadable or non-streaming mipmapped inputs. They also check disabled resource naming and a simulated non-Windows target. A separate report window check in all three languages excluded only the exact name `(Clone)`, kept `Mesh(Clone)` and preserved the totals.

In a separate fixture, 13 readable Crunch textures from a previous Windows build were placed in individual NDMF containers. After SDK completion and a fresh bundle reload, all 13 had distinct assigned names in both modes. The compressed bytes, formats, mip settings and material/menu sharing matched the inputs. All 13 input containers and their metadata were unchanged.

This fixture covers the selected textures only. The full source avatar, Unity 2022.3, other graphics backends, upload time and VRChat client behavior were not tested in this round.

## 0.8.9-beta.3

All 224 synthetic Editor cases passed in both Gamma and Linear on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. New cases cover cyclic managed references, clip events and object keys, pre-existing obfuscated names and late output changes. The report window retained its category filters across language changes. Older reports remained readable.

A separate comparison alternated the previous and current dependency scans after warmup. Two Editor sessions used opposite starting orders, with eight pairs each. Every run returned the same objects in the same order. The table gives the median time per scan across all 16 pairs.

| Input | Fields visited, before → after | Previous | Current |
| --- | ---: | ---: | ---: |
| Reloaded Windows avatar prefab | 1,310,955 → 85,106 | 202.6 ms | 42.1 ms |
| 1,238 clips from that bundle in a test controller | 2,010,031 → 1,498,842 | 281.8 ms | 221.0 ms |
| 48 synthetic clips with long binding paths | 1,591,129 → 39,527 | 202.2 ms | 6.8 ms |

These are isolated traversal measurements. A reloaded bundle exposes a different graph from the original Editor build. Total build time, upload time, Unity 2022.3 and VRChat client behavior were not retested here.

## 0.8.9-beta.2

The same 220 synthetic Editor cases passed in Linear and Gamma color spaces on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4.

- An Animator float parameter named `blendShape.Decoy` lost its curve in the previous release when pruning a matching empty shape. Its curve now survives and follows the renamed parameter.
- Two synchronized groups of three and two inputs became two outputs. Three independent inputs stayed separate. Sampled positions, normals and tangents matched in both modes. Additional cases cover shared clips under different Animator roots, manual exclusions and an MMD-protected mesh.
- Removing a zero-weight shape left all three base vertex streams byte-identical. Both Windows AssetBundles reloaded successfully. Sampling the merged clip at 0.25 and 0.75 seconds reproduced the expected weight and position. Audio, menu icons and material mask references also passed.

These checks do not establish full-avatar build times, external animation compatibility or VRChat client behavior. Unity 2022.3 was not rerun for this beta.

## 0.8.9-beta.1

All 214 synthetic Editor cases passed on Unity 6000.0.67f1, Windows x64, Direct3D 11, Avatar SDK 3.11.0-beta.3 and NDMF 1.15.4. The Gamma run used the source tree. The Linear rerun used the package files from the released ZIP.

- In both modes, local menu parameters stayed linked to the Animator with asset renaming disabled. Reloaded Windows AssetBundles retained menu icons, shared reflection and MatCap masks, Animator audio references and empty audio slots.
- Comparison checks detected a broken nested Animator path even with a matching path at the avatar root. They sampled both a merged pair and an unrelated renderer. The unsaved source mesh and its weights survived closing the comparison.
- GPU checks covered every mip of unreadable DXT1, DXT5, BC4 and BC5 test textures with both linear and sRGB input settings. A deliberately corrupted lower mip was rejected.

This run covers synthetic assets. Full-avatar build time, Unity 2022.3 and VRChat client behavior were not retested for this beta.

## 0.8.8

This release uses the processing code and Unity asset GUIDs tested in 0.8.8-beta.1. Basic VRChat model functions passed a client smoke test before promotion. The 149 Editor cases and the Windows bundle readback below cover the promoted audio fix.

## 0.8.8-beta.1

- All 149 Editor cases passed on Unity 6000.0.67f1 with Avatar SDK 3.11.0-beta.1. The mixed-resource cases cover both modes, including file imports for audio first encountered during SDK completion after native textures have been saved.
- The Windows test avatar retained 291 AudioClips and all 326 populated Animator audio slots after SDK preprocessing and in the reopened LZMA bundle. The build used 291 native audio copies and 199 file-imported texture copies. All 145 Animator audio behaviour slots aligned with the full reference bundle.
- All 213 clips shared by the reproduced failure and the fix in the same Editor session have identical encoded payloads and playback metadata. Comparing the fix to the older complete baseline found 17 encoded payload differences and identical playback metadata. The 322 texture records, 3,750 material texture slot records, and 161 sampled mip levels matched the older baseline. The test covers local bundle content. VRChat client audio playback still needs its own check.

## 0.8.7 (Release withdrawn)

The release ships the processing code and Unity asset GUIDs from 0.8.7-beta.3. The basic VRChat model-function smoke test was completed before promotion. The 137 Unity Editor cases and Windows bundle comparison below cover the promoted code. PC-to-mobile synchronization and runtime texture streaming still need separate client checks.

A subsequent Windows comparison reproduced missing Animator audio references when both native copy routes ran. The same 0.8.7 processing code retained all 291 AudioClips and 326 populated Animator audio slots when only native texture copying was disabled. The audio loss was already present when SDK preprocessing returned.

## 0.8.7-beta.3

- All 137 Editor cases passed on Unity 6000.0.67f1 with Windows x64, Direct3D 11 and Avatar SDK 3.11.0-beta.1. The 12 new texture cases cover both modes, DXT1/DXT5/BC7, Read/Write on and off, late SDK icons, shared references, source-file isolation and importer fallback.
- A same-avatar comparison against beta.2 changed 188 of 199 imported texture copies to the native route. ABO asset preparation took 13.20 s and 5.37 s respectively. The SDK preprocess callbacks took 195.80 s and 170.04 s, and local LZMA packaging took 86.01 s and 69.88 s. These are two sequential runs with possible cache and order effects. Upload time was outside the measurement.
- Both Windows bundles reopened. All 322 referenced Texture2Ds matched by name, Unity image hash, storage and sampling settings. GPU sampling matched across all 161 mip levels from 16 selected textures. All 3,750 material texture-slot records matched, including scale, offset and 343 populated slots. Both runs had 87 supported materials, 172 synced parameters, a valid Humanoid and no ABO build marker. They logged the same two texture-stat messages and one duplicate-Spine message.
- The local LZMA package sizes were 91,229,635 bytes for beta.2 and 89,376,723 bytes for beta.3. The latter package omitted 78 AudioClips. The two packages establish texture and material parity only, and their total size and time differences cannot be attributed to texture copying alone. Runtime streaming and VRAM use need separate client checks.

## 0.8.7-beta.2

- 125 Editor cases passed on Unity 6000.0.67f1 and Avatar SDK 3.11.0-beta.1. The checks include shared textures, late resources, retained-source identifiers, nested Animator roots, duplicate paths and Poiyomi shader locking.
- In a 3,325-query renderer-binding probe across 22 Animator roots, all resolved renderer sets matched. Median time was 187 ms for repeated hierarchy walks and 0.54 ms with a fresh per-root index. This measures only path lookups.
- A separate preparation and audit comparison copied 334 textures and 291 encoded audio clips on each run. The first pair's 8,343 audit rows matched exactly. Warm preparation did not speed up in that comparison. Beta.2 used Unity's file import route for textures.
- On one Windows avatar, sequential SDK preprocess callbacks took 176.81 s with the candidate and 180.24 s with beta.1. The hierarchy stage took 0.11 s and 6.04 s respectively. Both outputs had 87 materials with supported shaders, 172 synced parameters that retained their names, and matching rename counts. These runs exclude AssetBundle packaging and upload. Cache and run-order effects remain.

## 0.8.7-beta.1

On Unity 6000.0.67f1 with Avatar SDK 3.11.0-beta.1, 115 Editor cases passed. They cover the core build processor, Thry/Poiyomi shader handling, late SDK resources and dependency snapshots.

- Both modes keep the same network-synced expression names under randomized builds with different parameter lists. The cases check menu and Animator bindings, parameter drivers, PhysBone suffixes and continued renaming of local parameters.
- If locking is skipped, SDK completion keeps the original readable shader. If locking succeeds, the randomized compiled copy retains its lock status. The tests also check locking cache reuse and rendered pixels.
- A Windows avatar bundle built through the SDK's local Build API reopened successfully. All 172 synced parameters avoided ABO renaming and 81 local parameters were obfuscated. All 87 renderer materials had supported shaders, including the six materials on the previously affected prop. The run produced no unlocked-shader stripping messages. It used Poiyomi Toon 10.0.29.
- PC-to-mobile synchronization in the VRChat client remains open.

## 0.8.6

**0.8.6** promotes the processing code from **0.8.6-beta.4**. Only release metadata differs within the distributed package. The Editor and bundle results below come from the tested beta.4 code and earlier checks identified by version. The release also includes the Thry/Poiyomi locking fix and the shader, audio and resource-scan optimizations.

### 0.8.6 and earlier checks

| Check | Result and scope |
| --- | --- |
| Basic VRChat smoke check | The avatar creator completed a basic online model-function check before promoting beta.4. The result applies to the tested avatar and its settings. |
| Dependency snapshots | Eight new cases pass in both modes. Public preparation and repeated SDK completion discover later resources; final audits reflect rewritten references. Unchanged graphs retain identical audit entries, cyclic/shared menu references remain intact, and source texture/importer bytes are unchanged. SDK processing is also checked with auditing disabled. |
| Full-avatar timing | Sequential beta.3/candidate builds use the same avatar/settings and SDK `None`/LZMA flags. Main auditing scans once instead of twice, with 8,669 nodes; SDK completion scans three times instead of five, with 8,715 nodes each. SDK scan time drops from 17.12 to 11.01 seconds. Whole preprocessing takes 158.63 versus 161.10 seconds, bundling 156.76 versus 148.24, and total time 316.38 versus 310.32: about six seconds less in this pair. Both retain 135 materials, 42 shaders and 2,043 audit entries with matching category/type/reason counts. Randomized names, hierarchy paths and permutation counts differ. Cache/order effects remain, so this is not a fixed speedup or a byte-identical output claim. |
| Output reload | Both full LZMA prefabs reload without missing shaders or ABO markers. Their traversed dependency graphs have matching type counts, metadata for 39 AudioClips, size/shape/bone-count summaries for 85 meshes, import/storage summaries for 393 Texture2Ds, and 4,146 material texture-slot signatures including null slots and scale/offset. This does not compare every vertex/pixel, enumerate all unused packed subassets or establish VRChat client behavior. |
| Native audio contracts | Eight cases pass across both modes and all three audio load types. Copies retain the complete native serialized contract, shared references and generated names without new WAV files. Late SDK audio is persisted independently, repeated completion reuses it, and source bytes/importer metadata remain unchanged. A separate LZMA probe builds a bundle containing only copies: all three audio load types load, one Decompress-on-Load PCM comparison matches an independent reference bundle, and the paired reference/copy resources address the same encoded byte range. |
| Controlled audio-stage timing | For the same 325 imported clips, the file route takes 37.90 seconds including preparation, reference rewriting and saving; the native route takes 0.22 seconds. Preparation alone takes 37.84 versus 0.033 seconds. These sequential runs use the same input set and Editor session, with unchanged source memory. This measures the audio stage, rather than a full-avatar speedup or upload time. Textures retain their existing file/importer route; other targets and direct/manual processor calls retain file-based audio. |
| Paired full-avatar timing | With the same test avatar/settings and only the audio route switched in memory, the file route takes 198.75 seconds of SDK preprocessing plus 140.76 seconds of LZMA bundling, 340.47 seconds total. The native route takes 166.78 plus 159.23 seconds, 326.96 total: about 13.5 seconds less overall in this pair. Main resource preparation drops from 47.41 to 11.91 seconds, while bundling takes longer. Both builds succeed, source component hashes and the unsaved-scene flag remain unchanged, and output sizes are 92,527,828 versus 92,537,240 bytes. The file run precedes the native run; cache/order effects and per-build randomization are not eliminated. These measurements do not promise a fixed whole-build speedup. |
| Paired full-bundle audio reload | Each reloaded prefab reference graph exposes 39 distinct AudioClips. The multisets of native sample/loading/codec metadata match, every audio resource name is generated, and neither graph has missing shader references or an ABO marker. The temporary route-selection patch is removed after the comparison. This checks the traversed reference graph, rather than enumerating every unused packed subasset or testing playback in VRChat. |
| Shader compilation and locking cache | Seven new cases pass in Unity 2022.3.22f1. Two randomized builds reuse the same native Thry lock-cache path while receiving different final generated shader names, in both modes. Skipped locking retains readable independent source files. Native compiled copies of a synthetic Unlit shader, lilToon 2.4.1 and locked Poiyomi 10.0.28 retain property/pass counts and identical rendered pixels. A separate three-shader bundle reload retains all three generated names. |
| Earlier beta.2 full-avatar timing | With the processing options retained, SDK preprocessing takes 225.4 seconds and the candidate prefab builds with the SDK's `None`/LZMA flags in 96.9 seconds, producing 92,483,557 bytes. A prior successful SDK report for the test project records 835.3 seconds for the bundle stage and 93,544,018 bytes. These are different runs with different cache histories, rather than a controlled cold-cache A/B test or a promised speedup. Upload/network time is excluded. A separate LZ4 diagnostic is excluded from this comparison. |
| Earlier beta.2 candidate bundle reload | The LZMA bundle reloads with 135 materials and 42 referenced shaders, with no missing shader references. Thirty-four shaders retain generated names; eight keep existing built-in/mobile or fixed-identity exceptions. No ABO editor marker remains. Source component serialization is identical before/after the full-copy build. This check covers the local bundle output. |
| Shader-source locking | Nine cases pass with ThryEditor 2.74.3 and Poiyomi Toon 10.0.28. They cover both modes, saved independent source files, relative includes, the locker's native API, a full 32-character username prefix, late SDK shaders, repeated preparation and safe retention without an import folder. The original implementation fails all five initial source-contract cases. |
| Prior client retest | Before 0.8.5 promotion, the avatar creator repeated the VRChat check and reported normal gesture-driven clothing changes. This is targeted feedback for that avatar and configuration, rather than exhaustive client or world coverage. |
| Prior basic client smoke test | Before requesting promotion of **0.8.4-beta.1**, the avatar creator completed a basic online model-function check without reporting a problem. This does not establish complete menu, Animator, PhysBone, network, face-tracking or MMD-world coverage. |
| Inspector UI from 0.8.4-beta.1 | In Unity 2022.3.22f1, the centered wordmark and title are displayed with standard IMGUI controls. The two MMD options are adjacent. Real Windows clicks, mixed English/Chinese text entry and Ctrl+Z were checked on a disposable test object. The source avatar component settings remain unchanged. This does not exhaustively cover every input method or editor theme. |
| Prior MMD client result | The avatar creator reported working MMD expressions with **0.8.1-beta.1** and **Obfuscate MMD expressions** disabled. That version kept the whole name table; this report does **not** validate selective Aggressive naming or the new MMD object-name option. |
| Prior MMD client comparison | On **0.8.2-beta.3** in Aggressive mode, the avatar creator reported missing MMD expressions with **Rename MMD objects** enabled and **Obfuscate MMD expressions** disabled. Turning only **Rename MMD objects** off, with other settings unchanged, restored expressions. This identifies an object-name/path compatibility problem in that tested avatar/world combination. Selective shape naming worked there with object paths retained; this does not establish compatibility with every MMD world. |
| Generated material references | Eight saved-material cases cover both modes, readable/unreadable generated masks and resource naming on/off. Pre-fix processing shared with 0.8.2 fails six cases by clearing valid references; the fix passes all eight. Checks retain shared reflection/MatCap bindings, empty slots, pixels, texture transforms, values, keywords, pass state, render queue and source inputs. A separate Texture Compressor integration probe reproduces a lost main texture before the fix and retains it afterward. |
| Original-project visual retest | After updating to **0.8.3-beta.1**, the avatar creator reported that the originally affected outfit's reflection/MatCap appearance was correct. This is targeted visual confirmation for that avatar and configuration, not exhaustive shader, world or avatar-feature coverage. |
| Native Unity regressions | Fresh checks pass eight dependency-snapshot, 77 core, 30 enhancement, eight saved-material, 12 late-resource, nine shader-source, seven shader-performance and eight audio-performance cases: 159 total in Unity 2022.3.22f1 with Poiyomi 10.0.29 and ThryEditor 2.74.4. Each case checks native log errors. The core suite is imported as a normal Editor test assembly so Unity registers its AssetPostprocessor for batch-import observation. |
| Late SDK resources | A baseline run retains 70 original menu-icon textures and nine Animator objects introduced after the main pass. The candidate names those resources in a full SDK copy and a saved output prefab, while retaining visible labels and source component memory. Four unsupported unreadable generated textures retain their names; this is not a claim that every resource can be renamed. |
| Serialized resource probe | A separate menu/Action-controller carrier is built as an AssetBundle and reloaded. Its 38 menus, 156 icon references, 100 native-queryable Animator states, parameter defaults, layer metadata and clip metadata retain the recorded signature; no original icon names remain. This is a resource serialization check, not a complete uploaded VRCA or client test. |
| Full-avatar diagnostic scope | The current performance probe logs 30 LLC/lilToon missing-fur-property errors and one failed Humanoid-rebuild probe; preprocessing succeeds using the validated original-Avatar fallback. This is not a zero-error-log result. The earlier 0.8.5 baseline/candidate comparison logged 26 texture-property errors and one failed rebuild probe in both runs; that older comparison does not establish an exact current baseline. |
| Earlier full avatar build comparison | On **0.8.3-beta.1**, the local candidate passes 16 renderer pairs, 35 geometry/pose/shape samples, 33 material slots and 2,108 dependency-file checks in Aggressive mode, with zero missing bindings or observed native errors. Source memory and dependency files remain unchanged. The two MMD opt-in options are off; experimental UV/texture rotation remains enabled on this test avatar. |
| Earlier original-Avatar fallback probe | On **0.8.2-beta.3**, a separate native full-avatar probe tested the MMD object-name option both off and on. A non-bone body node listed in the imported skeleton description could be renamed while retaining the original Avatar and all Human-bone Transform identities. This verifies that case, not support for every rig that fails rebuilding. |
| Earlier material-fixture SDK callback chain | The actual Git-installed **0.8.3-beta.1** candidate passes the SDK callback chain on a full avatar copy with an added generated-texture fixture. Reflection/MatCap masks and the main texture remain present after final serialization; shared mask identity, enabled effects and mask pixels are preserved. The output material and mask are saved, 53 Human bones remain, no editor marker or native error remains, and original source memory is unchanged. This is separate from a VRChat upload, Play-mode entry or client test. |
| VPM SDK build on a second avatar | With VPM-installed **0.8.2-beta.3** and **Rename MMD objects** enabled, the `sdk-preprocess` audit records 343 object renames out of 1,199 objects and 127 shuffled sibling groups. The previously named `Body` and `Body_b` meshes have generated output paths, matched by their retained-shape name sets. The shape count stays at 303: 251 names change and 52 MMD-compatible names remain. The original-Avatar fallback accepts non-bone MMD object renaming. This is a read-only report review, not a separate geometry comparison or VRChat client test on that avatar. |
| Earlier source isolation (0.8.5) | All 19,730 protected source-asset, saved-scene, ProjectSettings and Unity manifest/lock files matched that baseline. The 77 ABO installation files were tracked separately. Source component memory/settings and the unsaved-scene flag were retained; temporary fixtures were removed without saving the source scene. Generated caches were outside that protected-source count. The new shader-source cases also compare their input shader/include/importer bytes and source-material serialization. |
| Package checks | Local .NET checks pass 60 update-policy, 28 naming, 166 texture-block and 25 VPM-policy assertions. All 33 Python tests pass. TGZ, ZIP and unitypackage archives each read back all 77 product files, including the editor-only wordmark and its metadata. Unrelated texture files remain rejected. |

The [package CI workflow](https://github.com/AKaNecoo/AvatarBuildObfuscator/actions/workflows/package-ci.yml) reruns the Unity-independent checks and publishes archives only after they pass. It does not run the Unity Editor or a VRChat client in CI.

</details>

## Run the checks

From the repository root, use Python 3.12 and .NET 10:

```sh
dotnet run --project Tests~/UpdatePolicy/UpdatePolicy.Tests.csproj --configuration Release
python -m unittest discover -s Tests~ -p 'test_*.py' -v
python Tools/ci_package.py
```

`ci_package.py` validates the package identity, license, GUIDs and metadata, then builds and reads back reproducible TGZ, ZIP and unitypackage archives. Its output is placed under the local `Artifacts/` directory.

Unity Editor checks are opt-in. In a disposable Unity 2022.3 project or a Unity 6.0 project using the matching Avatar SDK, install NDMF and copy `Tests~/Editor` and `Tests~/Runtime` with their assembly definitions under `Assets`. An Editor script can call `AvatarTools.Obfuscation.Validation.GuardValidation.RunAll(outputJsonPath)` to create and run synthetic fixtures. Run `RunNativeTextureCopies(outputJsonPath)` on Unity 6.0 with Windows x64 and Direct3D 11 to exercise the native texture route. Full-avatar comparison uses `FullAvatarValidation` with an avatar you are authorized to test. Review the output and remove the temporary fixture assets after testing.

For diagnostics and subtree coverage, call `RunDiagnostics(outputJsonPath)` and `RunScopes(outputJsonPath)`. Use `RunCompressedMips(outputJsonPath)` with a graphics device. For `RunBundleRoundTrip(outputJsonPath)`, select Windows Standalone x64. It runs NDMF and ABO's SDK completion callback, then builds and reopens a local AssetBundle in each mode. It does not upload an avatar.

The same `GuardValidation` class provides `RunEnhanced(outputJsonPath)`, `RunMaterialReferences(outputJsonPath)` and `RunLateResources(outputJsonPath)` for the enhancement, saved-material and late-resource suites. `RunShaderSources(outputJsonPath)` adds nine opt-in source and locking cases requiring ThryEditor and Poiyomi Toon. `RunShaderPerformance(outputJsonPath)` adds seven cache and rendered-copy checks and requires lilToon and a loaded, locked Poiyomi shader. `RunAudioPerformance(outputJsonPath)` adds eight native-audio and late-persistence checks. `RunDependencySnapshots(outputJsonPath)` adds twelve dependency and import checks. Use a separate JSON output path for each suite. Import the test assembly through Unity to register the AssetPostprocessor used by the tests.

For the 0.9.1 texture regressions, use a Windows x64 D3D11 editor with the built-in render pipeline, lilToon 2.4.1 and Poiyomi Toon 10.0.27. Call the following methods on `GuardValidation` with a distinct JSON output path for each suite. Repeat in Gamma and Linear.

| Methods | Coverage |
| --- | --- |
| `RunStaticLayers`, `RunLayerBundle` | Size ratios, filtering, alpha edges, detached references and serialized output |
| `RunIslandLayout`, `RunIslandBundle` | Local bands, whole-atlas shifts, independent color layers, mip tails and saved UVs |
| `RunSamplingGroups`, `RunShaders`, `RunBuildReuse` | Shared samplers, emission, swaps, pathless shaders and retained inputs |
| `RunTextureBudget`, `RunRotationBundle`, `RunRepeatBundle` | Budget limits, repeated builds and mip payloads |

The public fixtures use synthetic inputs. The archived hierarchy and its texture subset are separate checks with private assets.

Local audit JSON includes a `Timings` array with stage names and elapsed seconds for ABO processing. Measure the SDK's AssetBundle stage and network upload separately. For a performance comparison, keep the avatar, settings, target, compression and cache state equivalent. Warm up both versions, alternate their order and record multiple paired runs. Thermal throttling and background load can affect individual times.

For a fresh Assets installation in a disposable project, `python Tools/sync_to_test_project.py <project>` copies the package with its existing GUIDs. It refuses an existing target directory or `.meta`, an existing UPM installation and linked project directories. Use the package manager to update existing installations.

## Remaining limits

- Resource completion runs at its registered SDK callback. Callbacks afterward can still introduce resources. It does not rerun geometry transforms or restore BlendShapes already removed earlier; integrations must expose required shape usage before shape processing.
- Keep both **Obfuscate MMD expressions** and **Rename MMD objects** off when MMD expressions are required. The 0.8.2-beta.3 client comparison confirmed failure with object renaming enabled and recovery after disabling it. That comparison covers one avatar/world combination; other MMD worlds and custom external names/paths still need testing. Conservative retains the whole MMD name table, but changing object paths can still break externally owned animations.
- The installation guide includes VCL as a VPM manager. The configured link targets and generated repository page are checked; native repository registration, installation and updating in VCL have not been separately exercised.
- The generated-texture fix has Editor/SDK checks and the original-project visual feedback described above. Build comparisons sample selected geometry, poses, shapes, materials and references. They do not exhaustively verify every Animator transition, expression menu, PhysBone, network synchronization or face-tracking interaction, or every outfit/shader combination.
- SDK-preprocess audits describe references at that callback, including references from editor-only components. They are not a final VRCA inventory: retained-resource counts alone do not establish which resources survive final serialization.
- Quest/iOS behavior and every shader or custom integration have not been tested. Aggressive mode and experimental UV/texture rotation need avatar-specific checks.
- Obfuscation is not encryption or a guarantee against extraction. Texture pixels, final geometry and required dynamic BlendShapes can still be recovered from a build.
