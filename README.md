# DCL CT Surgery

A desktop simulator that teaches the steps of a splenectomy in a dog with a (fictional) splenic tumour: 13 stages from the case and the CT to the closure of the skin, with soft tissue, bleeding that follows what the surgeon does, vital signs, a practice mode and an exam mode. Unity 6, macOS and Windows.

**[한국어 안내는 아래에 있습니다.](#한국어)**

> For education only. The case, the spleen and its tumour are fictional; most forces, distances and colours are engineering choices, not measurements. Neither the procedure nor the translations have been validated by clinicians. Not a competency assessment, and not for diagnosis, treatment or surgical planning.

Development has stopped. The project is published as it is; there is no support.

## Build

1. Install Unity **6000.6.0f1** with Mac or Windows build support.
2. Build from the command line, or open `Applications/CTSplenectomy` in Unity:

```bash
/Applications/Unity/Hub/Editor/6000.6.0f1/Unity.app/Contents/MacOS/Unity -batchmode -quit -projectPath "$PWD/Applications/CTSplenectomy" -executeMethod BuildMac.Build -logFile build.log
```

The app is written to `Applications/CTSplenectomy/Builds/macOS`. For Windows use `BuildMac.BuildWindows`. The build stops when a stitch rule of `docs/SUTURE_STANDARD.md` is broken.

| Option of the app | What it does |
|---|---|
| `-surgeryLanguage en` | language: `ko en zh-Hans ja es fr de pt-BR ru ar hi` (also on the start page) |
| `-surgeryLanguageShots folder` | one picture of the screen per language, then the program ends |
| `-batchmode -nographics -surgerySelfTest -quit -logFile test.log` | self-test; needs about 15 GB of memory |
| `-surgeryGuidedWalk practice` | closes the wound by pointer as a user would |
| `-surgeryPreviewStage 5` | starts at a stage, counted from 0 |

## Languages

The program is written in Korean and translated where text is shown (`Assets/Surgery/UI/Localization.cs`). Each language is one file in `Assets/Surgery/UI/Resources/Languages`.

The translations were made by an AI model and have **not** been checked by a veterinary surgeon. Corrections are welcome: edit the `to` side. To add a language, copy `en.json`, translate the `to` sides (keep `{0}`, `{1}` and the tags), and add a line to `Languages` in `Localization.cs`. Texts seen without a translation are logged as `DCL_LANGUAGE_MISSING`.

## Folders

| Folder | Content |
|---|---|
| `Applications/CTSplenectomy` | the Unity project; values and their sources in `Assets/Resources/SurgeryProfile.json` |
| `Shared/com.digitalcadeva.haptics` | haptics package |
| `tools` | Blender and Python scripts that made the patient, instruments, room and textures |
| `docs` | sources for the surgical content, suture standard |

Issue, pull request and `N…` numbers in comments belong to a former private tracker. Some source notes name lectures and videos that were watched for reference; none of that material is included.

## Licence

**[CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/): credit is required and commercial use is not allowed** (`LICENSE`). This covers the code and our own models, textures, texts and translations. Credit it like this:

> DCL CT Surgery, DCL, https://github.com/HwangDongYoon/dcl-surgery, CC BY-NC 4.0

The dog, the CT, the hands and the engine packages keep their own licences: `THIRD_PARTY_NOTICES.txt`. Unity itself is not included and has its own terms.

---

## 한국어

가상의 비장 종양이 있는 개의 비장 절제술을 13단계로 익히는 PC용 시뮬레이터입니다. 환축과 CT 확인부터 피부 봉합까지 이어지며, 연습 모드와 시험 모드가 있습니다.

> 교육용입니다. 증례와 종양은 가상이고, 힘·거리·색의 값은 대부분 공학적으로 정한 값입니다. 수술 과정과 번역은 임상 검증을 받지 않았습니다. 역량 평가, 진단, 치료, 수술 계획에 쓸 수 없습니다.

개발은 끝났고 현재 상태 그대로 공개합니다. 빌드는 위의 명령을 씁니다. 언어는 시작 화면에서 고릅니다. 한국어가 원문이고 나머지 10개 언어는 AI가 옮긴 것이라 틀린 곳이 있을 수 있습니다.

**사용할 때는 출처를 반드시 표기해야 하고, 상업적으로는 쓸 수 없습니다** ([CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/deed.ko)). 코드와 직접 만든 모델, 그림, 글, 번역에 모두 적용됩니다. 표기 예:

> DCL CT Surgery, DCL, https://github.com/HwangDongYoon/dcl-surgery, CC BY-NC 4.0

개 모델, CT, 손 모델의 라이선스는 `THIRD_PARTY_NOTICES.txt`에 있습니다.
