# Bundled 3DMigoto host — notices

Three binaries here are shipped byte-identical from official upstream releases; the configuration is
DollMI's own. Nothing is linked into the DollMI application (MIT, repo root).

| File | Source | License |
|---|---|---|
| `3DMigoto Loader.exe` | `3Dmigoto-1.3.16.zip` (`loader\x64\`), <https://github.com/bo3b/3Dmigoto> release 1.3.16 | GPL-3 (bo3b, DarkStarSword et al.) |
| `d3d11.dll` | `XXMI-PACKAGE-v1.2.3.zip`, <https://github.com/SpectrumQT/XXMI-Libs-Package> release v1.2.3 (a maintained 3Dmigoto build; source <https://github.com/SpectrumQT/3Dmigoto>) | GPL-3 |
| `d3dcompiler_47.dll` | Same XXMI package. Microsoft "Direct3D HLSL Compiler for Redistribution" 10.0.22621.3233, Authenticode-signed | Microsoft redistributable terms — **not** GPL |
| `d3dx.ini` | Written for DollMI, using 3DMigoto's documented keys | GPL-3 |
| `LICENSE.GPL.txt` | The GNU GPL v3 text, for the components above | — |

SHA-256 of the shipped files, and of the release zips they were taken from:

```
f53f13e2aa476c1afcadf1fb47d35f2e9ee6b805ff57c78a2dd5468de7b036ca  3DMigoto Loader.exe
5c33ab9ead669543d4541fbb9b170f56234049cc976c5d8d36472f9df0ff9074  d3d11.dll
86110ac1986ff0e4f35e1a797a3ede99233c4a5bd12edacc6dd45750e22b4171  d3dcompiler_47.dll
1e097eaed99270f2444e3a70eff68194b751f6be19d0edadc40a780074152558  3Dmigoto-1.3.16.zip
00cb5eafa7fae0848595d15ddff933ff0d6290500a0cf56b73b79a13e7d5a09e  XXMI-PACKAGE-v1.2.3.zip (GitHub-published digest)
```

Beware: `3dmigoto.com` is a phishing site unaffiliated with the real 3Dmigoto project.
