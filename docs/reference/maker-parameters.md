# Maker character parameters

Reference for the parameter model behind `chara_get`, `chara_set` and `param_list`: how a Chara Maker character's face, body, skin, eye and makeup values are stored, how a change is applied to the live `ChaControl` so that it shows on screen and is written to a saved card, and which runtime states can hide an edit.

`tools/gen_params.py` reads the shape tables in sections 3 and 4 and the row ids in section 5 to generate `data/params.json`. Keep the table layout intact when editing those sections.

## Summary

- Face and body shape are two float arrays (`shapeValueFace[52]`, `shapeValueBody[44]`) inside `chaFile.custom`. The live setters are `SetShapeFaceValue(idx, v)` / `SetShapeBodyValue(idx, v)`. They write the card array at once, but bone transforms move in `ChaControl.LateUpdateForce`, so wait one frame before a screenshot.
- Everything else is a plain field of `fileFace`, `fileBody` or `fileFace.baseMakeup`. After writing a field call the matching `ChangeSetting*` (cheap), or the composite-texture sequence (`AddUpdateCM*Flags`, `Create*Texture`, `Set*BaseMaterial`), or `ChangeHead` for the head type (heavy). Section 5 has the exact call per field.
- A write into `chaFile.custom` is persisted by the single Save path, which does no range check. At SET time vanilla `SetShape*Value` stores the value in the card array first and only then evaluates the curve; a value outside [0,1] makes `AnimationKeyInfo.GetInfo` throw inside `ChangeValue` after the bad value is already stored. At LOAD time vanilla `CheckDataRange` clamps shape values to [0,1] and resets unknown IDs to 0. The installed SliderUnlocker (slider range -1.0..2.0) removes both limits; a registry must detect it and clamp accordingly (2.2).
- Hazards: a Maker UI refresh clamps values to the live slider range and writes the clamped value back (7.2); makeup is only visible from `baseMakeup` while `nowCoordinate.enableMakeup` is false (8.3); runtime status values (`nipStandRate`, `skinTuyaRate`, `disableMouthShapeMask`, ...) change the picture without being card data; ABMX only sees per-index setters (6.4).

## 0. Conventions

- Legend: V = confirmed against the game's code or assets (location next to the claim). UNVERIFIED = inference. Pn = open runtime question, listed in section 9.
- Code locations refer to the game's `Assembly-CSharp` (class file and line, e.g. `ChaControl.cs:48`). They are pointers for maintainers who inspect their own copy of the game; no game code is included in this repository. A number in parentheses after a method name is a line in `ChaControl.cs` unless another file is named.
- Asset-derived numbers come from `abdata/list/customshape.unity3d` (text assets `cf_customhead`, `cf_custombody`: shape index to bone/component rows), `abdata/chara/bo_head_00.unity3d` (`cf_anmShapeHead_00`, 89 bones x 25 keys) and `abdata/chara/oo_base.unity3d` (`cf_anmShapeBody`, 119 bones x 25 keys). Magnitudes in sections 3 and 4 are valid for the FEMALE default head (headId 0) and FEMALE `oo_base` only. Other heads load other curve assets and the male path uses `ShapeBodyInfoMale` / `mm_base` (UNVERIFIED).
- Reference versions: Koikatu with BepInEx 5.4.23, KKAPI 1.45, KKABMX 5.4 and BepisPlugins 21.1 (SliderUnlocker, GUID `com.bepis.bepinex.sliderunlocker`). With a SliderUnlocker configuration of -100..200 the slider range is [-1.0, 2.0] in value units.
- Abbreviations in tables: `F` = `chaCtrl.fileFace` (= `chaCtrl.chaFile.custom.face`), `B` = `chaCtrl.fileBody`, `M` = `chaCtrl.fileFace.baseMakeup`, `chaCtrl` = the Maker's `ChaControl`.

## 1. Data model

### 1.1 Object graph (V: ChaInfo.cs 13-67, ChaControl.cs:48)

```
ChaControl : ChaInfo
  chaFile : ChaFileControl (: ChaFile)        persisted card data
    custom : ChaFileCustom { face, body, hair }   ChaFileCustom.cs
    coordinate : ChaFileCoordinate[]              clothes, accessories, optional makeup
    parameter : ChaFileParameter, status : ChaFileStatus
  fileFace => chaFile.custom.face   fileBody => chaFile.custom.body   fileCustom => chaFile.custom
  fileStatus => chaFile.status      fileParam => chaFile.parameter
  nowCoordinate : ChaFileCoordinate   a COPY of chaFile.coordinate[status.coordinateType] (ChaControl.cs:1802-1824)
```

Face and body have no separate live copy: every write to `fileFace.*` / `fileBody.*` is a write into the data that `SaveCharaFile` serialises. Clothes and makeup differ (8.3). `ChaFileFace`, `ChaFileBody`, `ChaFileHair`, `ChaFileMakeup` are `[MessagePackObject(true)]` string-key maps: every public property is serialised except members marked `[IgnoreMember]` (only `ChaFileFace.isPupilSameSetting`). `ChaFileCustom.SaveBytes()` writes int-length-prefixed MessagePack blobs for face, body, hair in that order; `LoadBytes` reads them and calls `ComplementWithVersion` on each. Versions (ChaFileDefine.cs): Face 0.0.2, Body 0.0.2, Hair 0.0.4, Makeup 0.0.0, Parameter 0.0.5, Coordinate 0.0.0, Clothes 0.0.1, Accessory 0.0.2, Status 0.0.0.

### 1.2 ChaFileFace (ChaFileFace.cs; defaults from `MemberInit` 217-265; `ComplementWithVersion` 268-289)

| Field | Type | Default | What it is | Live apply (ChaControl method) | ID category / range |
|---|---|---|---|---|---|
| `shapeValueFace` | float[52] | `cf_faceInitValue` (section 3) | 52 face morph values | `SetShapeFaceValue(int index, float value)` (5212) | [0,1] vanilla, see 2.2 |
| `headId` | int | 0 | base head mesh and its shape-curve asset | `ChangeHead(int _headId, bool forceChange = false)` (7056), heavy | bo_head 100 |
| `skinId` | int | 0 | DEAD: declared and initialised, never read | none | none |
| `detailId` | int | 0 | face skin micro-detail overlay (pores, fine lines) | `ChangeSettingFaceDetail()` (4357) | mt_face_detail 400 |
| `detailPower` | float | 0 | overlay strength | `ChangeSettingFaceDetailPower()` (4373) | 0..1 |
| `cheekGlossPower` | float | 0 | cheek specular shine | `ChangeSettingCheekGlossPower()` (4453) | 0..1, goes to shader `_SpecularPower` unclamped |
| `eyebrowId`, `eyebrowColor` | int, Color | 0, white | eyebrow texture and colour | `ChangeSettingEyebrow()` (4313), `ChangeSettingEyebrowColor()` (4324) | mt_eyebrow 406 |
| `noseId` | int | 0 | nose shading/outline texture | `ChangeSettingNose()` (4335) | mt_nose 414 |
| `pupil` | PupilInfo[2] | see 1.3 | [0] = left eye, [1] = right eye | `ChangeSettingEye(byte lr, bool updateBaseTex, bool updateMaskTex, bool updateColorAndOffset)` (3961) | |
| `hlUpId`, `hlUpColor`, `hlUpY` | int, Color, float | 0, white, 0.5 | main eye highlight: shape, colour, vertical offset | `ChangeSettingEyeHiUp()` (4163), `ChangeSettingEyeHiUpColor()` (4184), `ChangeSettingEyeHLUpPosY()` (4028) | mt_eye_hi_up 410; Y = `Lerp(0.1,-0.1,v)` |
| `hlDownId`, `hlDownColor`, `hlDownY` | int, Color, float | 0, white, 0.5 | lower highlight, same three | `ChangeSettingEyeHiDown()` (4201), `ChangeSettingEyeHiDownColor()` (4222), `ChangeSettingEyeHLDownPosY()` (4046) | mt_eye_hi_down 411; Y = `Lerp(0.1,-0.1,v)` |
| `whiteId`, `whiteBaseColor`, `whiteSubColor` | int, Color, Color | 0, white, white | sclera texture and two tints | `ChangeSettingWhiteOfEye(bool updateTex, bool updateColor)` (3893) | mt_eye_white 407 |
| `pupilWidth`, `pupilHeight` | float | 0.9, 0.9 | iris size, shared by both eyes | `ChangeSettingEyeScaleWidth()` (4100), `ChangeSettingEyeScaleHeight()` (4118) | shader value `Lerp(1.8,-0.2,v)`; Lerp clamps v to [0,1] |
| `pupilX`, `pupilY` | float | 0.5, 0.5 | iris offset inside the eye | `ChangeSettingEyePosX()` (4064), `ChangeSettingEyePosY()` (4082) | `Lerp(0.2,-0.6,v)`, `Lerp(-0.5,0.5,v)` |
| `eyelineUpId` | int | 0 | upper lash-line texture (texture name gets a `_headId` suffix when headId != 0) | `ChangeSettingEyelineUp()` (4239) | mt_eyeline_up 412 |
| `eyelineUpWeight` | float | 1 | DEAD (declared, initialised, never read) | none | none |
| `eyelineDownId` | int | 0 | lower lash-line texture | `ChangeSettingEyelineDown()` (4293) | mt_eyeline_down 413 |
| `eyelineColor` | Color | white | colour of both lash lines; the eyeline shadow colour is derived from `skinMainColor` (`UpdateEyelineShadowColor`) | `ChangeSettingEyelineColor()` (4264) | |
| `moleId`, `moleColor`, `moleLayout` | int, Color, Vector4 | 0, white, (0.5,0.5,0,0.5) | mole decal: texture, colour, placement | composite-texture kind Mole (6.2) | mt_mole 415; x=`Lerp(0.25,-0.25,l.x)`, y=`Lerp(0.3,-0.3,l.y)`, w=`Lerp(0,0.7,l.w)`; z unused |
| `lipLineId`, `lipLineColor` | int, Color | 0, white | lip outline decal | composite-texture kind LipLine | mt_lipline 404 |
| `lipGlossPower` | float | 0 | lip specular shine | `ChangeSettingLipGlossPower()` (4464) | 0..1, shader `_SpecularPowerNail` |
| `doubleTooth` | bool | false | snaggle ("double") tooth object visible | `VisibleDoubleTooth()` (4346) | |
| `baseMakeup` | ChaFileMakeup | see 1.5 | makeup used unless `nowCoordinate.enableMakeup` is true | see 1.5 and 8.3 | |
| `foregroundEyes`, `foregroundEyebrow` | byte | 0, 0 | draw order vs hair: 0 follow `Config.EtcData`, 1 hair over, 2 eyes/brows in front | `SetForegroundEyesAndEyebrow()` (6271-6305) | 0..2 |
| `isPupilSameSetting` | bool | computed | `[IgnoreMember]`; only the UI toggle uses it (CvsEye02.cs:580) | none | |

Teeth: `doubleTooth` is the only teeth parameter in the card. Ears: only shape indices 47-51 (section 3). Eyelashes: the two eyeline textures are the only lash-related fields. Mole is one decal.

### 1.3 PupilInfo (ChaFileFace.cs:292-358), one per eye

| Field | Type | Default | Meaning | Apply with `ChangeSettingEye(lr, ...)` (lr 0 = L, 1 = R, 2 = both; 7200 uses 2) |
|---|---|---|---|---|
| `id` | int | 0 | iris/pupil texture, category mt_eye 408 | `(lr, true, false, false)` |
| `baseColor`, `subColor` | Color | black, white | iris colours (the second is blended in by the gradient) | `(lr, false, false, true)` |
| `gradMaskId` | int | 0 | gradient mask texture, category mt_eye_gradation 409 | `(lr, false, true, false)` |
| `gradBlend`, `gradOffsetY`, `gradScale` | float | 0, 0, 0 | gradient strength, vertical shift, size; shader `_grad = (0, Lerp(-0.5,0.5,gradOffsetY), 0, Lerp(-1,1,gradScale))` | `(lr, false, false, true)` |

Overloads: `ChangeSettingEye(bool,bool,bool)` (3955, both eyes), `ChangeSettingEyeL/R(bool,bool,bool)` (3943/3949).

### 1.4 ChaFileBody (ChaFileBody.cs; defaults `MemberInit` 146-182)

| Field | Type | Default | What it is | Live apply | ID category / range |
|---|---|---|---|---|---|
| `shapeValueBody` | float[44] | all 0.5 | 44 body morph values | `SetShapeBodyValue(int index, float value)` (5367) | [0,1] vanilla |
| `bustSoftness`, `bustWeight` | float | 0.5, 0.5 | breast physics softness and gravity (dynamic bones) | `ChangeBustSoftness(float soft)` (5631) + `UpdateBustSoftness()` (5641); `ChangeBustGravity(float gravity)` (5653) + `UpdateBustGravity()` (5663); both: `UpdateBustSoftnessAndGravity()` (5624) | [0,1] (clamped on load) |
| `skinId` | int | 0 | DEAD (never read) | none | none |
| `detailId`, `detailPower` | int, float | 0, 0 | body skin detail overlay | `ChangeSettingBodyDetail()` (5061), `ChangeSettingBodyDetailPower()` (5078) | mt_body_detail 420 |
| `skinMainColor`, `skinSubColor` | Color | white, white | main skin tone and secondary tint, used by BOTH the face and the body composite textures | composite texture, 6.2 | |
| `skinGlossPower` | float | 0 | skin shine; shader `_SpecularPower = Lerp(skinGlossPower, 1, status.skinTuyaRate)` | `ChangeSettingSkinGlossPower()` (5090) | 0..1 |
| `paintId`, `paintColor`, `paintLayoutId`, `paintLayout` | int[2], Color[2], int[2], Vector4[2] | 0, white, 0, (0.5,0.5,0.5,0.5) | two body-paint (tattoo-like) slots | composite texture kinds Paint01/02 | paint mt_body_paint 421; layout preset ids bodypaint_layout 3 |
| `sunburnId`, `sunburnColor` | int, Color | 0, white | tan-line decal | composite texture kind Sunburn | mt_sunburn 422 |
| `nipId`, `nipColor`, `nipGlossPower`, `areolaSize` | int, Color, float, float | 0, white, 0.5, 0.5 | nipple/areola texture, colour, shine, areola diameter (shader `_nipsize`) | `ChangeSettingNip()` (4973), `ChangeSettingNipColor()` (4993), `ChangeSettingNipGlossPower()` (5005), `ChangeSettingAreolaSize()` (4981) | mt_nip 423; 0..1 |
| `underhairId`, `underhairColor` | int, Color | 0, white | lower-body hair texture and colour | `ChangeSettingUnderhair()` (5017), `ChangeSettingUnderhairColor()` (5033) | mt_underhair 424 |
| `nailColor`, `nailGlossPower` | Color, float | white, 0.5 | nail colour and shine | composite texture kind Nail; `ChangeSettingNailGlossPower()` (5103) | 0..1 |
| `drawAddLine` | bool | true | extra body outline/crease lines (shader `_linetexon`) | `VisibleAddBodyLine()` (5049) | |
| `typeBone` | int | 0 | proportion preset: selects the head-scale base (1.0 or `headCorrectValue`, ShapeHeadInfoFemale) and the `correctValue[]` offsets in ShapeBodyInfoFemale.cs:145-155. UI meaning of 0/1 is UNVERIFIED (P3). | set the field, then `chaCtrl.updateShape = true` (as `CvsBodyAll` does) | int |

`ComplementWithVersion` resets `nipGlossPower` to 0.5 when version < 0.0.2.

### 1.5 ChaFileMakeup (ChaFileMakeup.cs; defaults: ids 0, colours white)

| Field | Type | Meaning | Live apply | Category |
|---|---|---|---|---|
| `eyeshadowId`, `eyeshadowColor` | int, Color | eyeshadow | `ChangeSettingEyeShadow()` (4384), `ChangeSettingEyeShadowColor()` (4400); alpha forced to 0 for gag eyes | mt_eyeshadow 401 |
| `cheekId`, `cheekColor` | int, Color | blush decal | composite texture kind Cheek | mt_cheek 402 |
| `lipId`, `lipColor` | int, Color | lipstick | `ChangeSettingLip()` (4421), `ChangeSettingLipColor()` (4437) | mt_lip 403 |
| `paintId[2]`, `paintColor[2]`, `paintLayout[2]` | int, Color, Vector4 (default 0.5,0.5,0.5,0.7) | two face-paint decals | composite texture kinds Paint01/Paint02 + layout flags | mt_face_paint 405; layout: x=`Lerp(0.25,-0.25,l.x)`, y=`Lerp(0.3,-0.3,l.y)`, z=`Lerp(1,-1,l.z)`, w=`Lerp(-8,0.7,l.w)` (`CreateFaceTexture`) |

### 1.6 Two different default sources (V)

(a) Data defaults: `ChaFileFace.MemberInit` fills `shapeValueFace` from `ChaFileDefine.cf_faceInitValue` (ChaFileDefine.cs:380-436: 0 at indices 1, 7, 13, 41, 42, 44, 45, 50, 51; 0.5 elsewhere); `ChaFileBody.MemberInit` fills 0.5 everywhere. (b) The Maker's per-slider reset, Min and Max buttons use `CustomBase.defChaInfo`, a `ChaFileControl` loaded from the default preset asset (`CustomControl.cs:176` `defChaInfo.LoadFromAssetBundle(...)`; `ChaControl.LoadPreset` 298 knows `ill_Default_Female` / `ill_Default_Male`). Reset reads `defChaInfo.custom.face.shapeValueFace` (CvsFaceShapeAll.cs:287-308). The registry `default` column below is (a); the reset-button value (b) is UNVERIFIED and can differ (R: P12).

### 1.7 ID fields and valid values

Category numbers are `ChaListDefine.CategoryNo` (V, ChaListDefine.cs): bodypaint_layout 3, bo_head 100, mt_face_detail 400, mt_eyeshadow 401, mt_cheek 402, mt_lip 403, mt_lipline 404, mt_face_paint 405, mt_eyebrow 406, mt_eye_white 407, mt_eye 408, mt_eye_gradation 409, mt_eye_hi_up 410, mt_eye_hi_down 411, mt_eyeline_up 412, mt_eyeline_down 413, mt_nose 414, mt_mole 415, mt_body_detail 420, mt_body_paint 421, mt_sunburn 422, mt_nip 423, mt_underhair 424. Enumerate installed IDs (mods add IDs) with `chaCtrl.lstCtrl.GetCategoryInfo(category)` returning `Dictionary<int, ListInfoBase>` (ChaListControl.cs:22) or `GetListInfo(type, id)` (33); `Singleton<Character>.Instance.chaListCtrl` is what `CheckDataRange` uses. A registry must validate every ID against that dictionary before writing: vanilla only resets an unknown ID to 0 on LOAD (`CheckDataRange*`, ChaFileControl.cs:36-334), and with SliderUnlocker installed that load-time check is disabled (2.2), so an invalid ID would stay in the card.

## 2. Shape pipeline and range handling

### 2.1 From float to bone transform (V)

1. `SetShapeFaceValue(int index, float value)` (5212): no clamp; writes `chaFile.custom.face.shapeValueFace[index]`; if `InitEnd` calls `sibFace.ChangeValue(index, value)`; if `index == 33` calls `ChangeSettingEyeTilt()` (4136; material `_rotation = Lerp(+-0.02, shapeValueFace[33])`); sets `updateShapeFace = true`. Returns false if `index >= ShapeFaceNum` (52); returns true without doing anything for `sex == 0 && exType == 1`. `SetShapeBodyValue(int index, float value)` (5367) is the same for 44 body values, plus: male index 0 forced to 0.6 (1 if exType != 0); when `!hiPoly && sex != 0` the value is remapped into [0.2,0.8] (`cf_ShapeLowMin/Max`, index 0 exempt); index 13 becomes `Lerp(value, 1, status.nipStandRate)`; sets `updateShapeBody`, `updateBustSize`, `reSetupDynamicBoneBust`.
2. `ShapeInfoBase.ChangeValue(int category, float value)` (ShapeInfoBase.cs:173): for each CSV row of the category (file `cf_customhead` for face, `cf_custombody` for body; columns: key, source bone name, 3 pos use-flags, 3 rot use-flags, 3 scale use-flags) it calls `AnimationKeyInfo.GetInfo(name, rate, ref Vector3[] (pos, rot, scl), bool[] flags)` and copies ONLY the flagged components into that bone's `BoneInfo.vctPos/vctRot/vctScl`.
3. The curve is 25 keys per bone, piecewise linear (rate 0 = key 0, 0.5 = key 12, 1 = key 24). Binary format (AnimationKeyInfo.cs:357-385): Int32 count; per entry a 7-bit-length-prefixed string name, Int32 key count, per key Int32 number plus 9 floats (pos xyz, rot xyz in degrees, scale xyz).
4. Bone transforms are written LATER: `ChaControl.LateUpdateForce()` (558-660) consumes `updateShapeFace/Body` and runs `UpdateShapeFace()` (5269) / `UpdateShapeBody()` (5442), which call `ShapeHeadInfoFemale.Update()` / `ShapeBodyInfoFemale.Update()` to copy source values onto the destination bones' local transforms. `LateUpdateForce` is invoked from `Manager/Character.cs:350` (`Character.LateUpdate`) for every character. A screenshot taken in the same Update call as the setter shows the OLD pose: yield one frame, then capture at end of frame (R: P9).
5. Head destination bones (`ShapeHeadInfoFemale.DstBoneName`, identical to `SrcBoneName`, 59 entries): cf_J_FaceBase, FaceUp_tz, NoseBridge_ty, FaceUp_ty, FaceLow_tz, FaceLow_sx, CheekUp2_L/R, ChinLow, CheekLow_s_L/R, Chin_Base, ChinTip_Base, Nose_tip, NoseBase_rx, NoseBridge_rx, CheekUpBase, CheekUp_s_L/R, Eye_tx_L/R, megane_rx_ear, Eye_rz_L/R, Eye_tz, Eye01..Eye08_s L/R, Mayu_L/R, MayuMid_s, MayuTip_s, EarBase_ry L/R, EarUp L/R, EarLow L/R, MouthBase_ty, Mouth_L/R, MouthBase_rx, Mouthup, MouthLow. The head scale base depends on `typeBone` (1.0 or `headCorrectValue`).

### 2.2 Ranges: vanilla versus SliderUnlocker (V)

| Topic | Vanilla | With SliderUnlocker |
|---|---|---|
| Value passed to `AnimationKeyInfo.GetInfo` | rate 0 and 1 special-cased; otherwise `list[floor((n-1)*rate)+1]`; rate < 0 or > 1 throws IndexOutOfRange (AnimationKeyInfo.cs:177-245) | prefix clamps rate to [0,1]; postfix linearly extrapolates between first and last key (pos/scale `min + (max-min)*rate`; rotation via `CalculateRotation`, skipped for `cf_a_bust*_size` and thigh01 bones) (Core.SliderUnlocker.Hooks.cs / .Math.cs; exact hooked overload UNVERIFIED) |
| Maker slider range | [0,1] (UI shows 0-100); mouse wheel `Mathf.Clamp(v + delta*sens, 0, 100)` | slider min/max set to config (e.g. -1.0..2.0); `Mathf.Clamp(..,0,100)` patched to pass through; `CustomBase.ConvertTextFromRate/ConvertRateFromText` patched for min=0,max=100; `ResetAllSliders` re-widens on `ChaControl.Reload`; blacklist `sldWaistLowW` (body index 24 by name, UNVERIFIED) and `sldHairLength` stay [0,1] |
| Load | `CheckDataRangeFace/Body` clamp every shape value to [0,1], clamp areola/bust floats, reset unknown IDs to 0 (ChaFileControl.cs:36-334, run by `LoadCharaFile` unless `skipRangeCheck`) | `CheckDataRange` patched to always true: out-of-range values and unknown IDs survive load |
| Save | no range check (ChaFile.cs:68-145) | same |
| hiPoly | body values remapped to [0.2,0.8] when `!hiPoly && sex != 0` | `hiPoly` forced true around `SetShapeBodyValue`, `InitShapeBody`, `UpdateShapeBodyValueFromCustomInfo` |
| Highlight Y | `Lerp` clamps hlUpY/hlDownY to [0,1] | transpiler turns those `Mathf.Lerp` into `LerpUnclamped` |
| `cf_SteamShapeLimit` clamp | field absent in this build | patch is a no-op (ChaFileBody version 0.0.2) |

Effective range of a shape row: inside [0,1] the value is exact (piecewise linear over 25 keys). Outside it SliderUnlocker returns, per flagged position and scale component, `v0 + (v1 - v0) * r` where v0 and v1 are the component values at slider 0 and slider 1 (the numbers printed in sections 3 and 4), i.e. one straight line with the whole-range slope, not the slope of the last key segment. Scale components can reach zero or go negative (mesh collapses or inverts); rows where that happens inside the installed [-1, 2] range carry a "scale stays >0 only for slider in [a, b]" note in the table (derived from that formula, approximate, UNVERIFIED numerically). Rows also carry "no visible change for slider in [a, b]" where every driven component is constant over those key segments (a dead zone: moving the slider there changes nothing visible, so a tuning loop should skip it). The scan over all 96 rows found no such interval: in every row at least one driven component changes on every one of the 24 key segments (hit-collision bones excluded), so the female head 0 / `oo_base` data has no dead zones. Repeated numbers such as `0/0/0.005` appear because the default sits at slider 0, not because the slider is flat.

Registry consequences: (1) detect SliderUnlocker at runtime with `Chainloader.PluginInfos.ContainsKey("com.bepis.bepinex.sliderunlocker")`; when absent clamp every shape value to [0,1] (anything else can throw inside `ChangeValue` AFTER the bad value was already written into the card array); (2) when present, read its two config entries (section name not recorded here, enumerate the plugin's `Config.Keys` for "Minimum slider value" / "Maximum slider value", R: P5) and clamp to [min/100, max/100]; (3) for `bs_waist_low_w` use [0,1] regardless; (4) Lerp-mapped non-shape floats (pupil, layout, gradient) saturate at [0,1] visually, so clamp them to [0,1]; (5) rows with a scale note get their own tighter clamp. hiPoly: `ChaInfo.hiPoly` default true (ChaInfo.cs:193); all `Character.Create*` callers seen pass true; the Maker creation site was not located (UNVERIFIED, R: P1).

## 3. Face shape table (`shapeValueFace`, 52 values, `FaceShapeIdx`)

Columns: `idx` array index; `id` proposed registry id; `enum / JP` original `FaceShapeIdx` name and `cf_headshapename` Japanese name (ChaFileDefine.cs:279-); effect text is written for comparing against a reference image; `default` = `cf_faceInitValue`; last column = bones driven with component values at slider 0 / default / 1 (position in metres, rotation in degrees, scale as ratio; `(L/R)` = both sides; p = position, r = rotation, s = scale, then x/y/z; sxyz = all three scale axes equal). `[M]` = mouth-mask index (index 4 and 41-46, `cf_MouthShapeMaskID`): while `fileStatus.disableMouthShapeMask` is true, `UpdateShapeFace()` forces these to `cf_MouthShapeDefault`. "direction UNVERIFIED" = the visual direction of that axis was not derivable from key data alone; calibrate with a before/after render (R: P9). All 'Up = ...' direction words assume bone-local +Y is up and +Z is forward (typical for the Koikatsu rig) and are UNVERIFIED until calibrated (P9). Accessors for every row: get `chaCtrl.GetShapeFaceValue(idx)` (5255), set `chaCtrl.SetShapeFaceValue(idx, v)`. Range: soft [0,1], hard = 2.2. Apply class: none (applied in `LateUpdateForce`). Refresh flags: 7.3.

| idx | id | display name | enum / JP | visual effect (AI-facing) | default | bones: slider 0 / default / 1 |
|---|---|---|---|---|---|---|
| 0 | fs_face_base_w | Overall head/face width | FaceBaseW 顔全体横幅 | Overall head/face width (scale X). Up = wider face. | 0.5 | FaceBase sx 0.95/1/1.05 |
| 1 | fs_face_up_z | Upper-face block depth | FaceUpZ 顔上部前後 | Upper-face block depth (forehead/eye plate forward-back) + nose-bridge root. Up = forward. Default is the LOW end. | 0 | FaceUp_tz pz 0/0/0.005; NoseBridge_ty pz 0.0145/0.0145/0.021 |
| 2 | fs_face_up_y | Upper-face block height | FaceUpY 顔上部上下 | Upper-face block height (forehead/eye line up-down) + nose-bridge root. Up = block moves up (direction UNVERIFIED). | 0.5 | FaceUp_ty py 0.025/0.03/0.035; NoseBridge_ty py 0.02/0.025/0.03 |
| 3 | fs_face_up_size | Upper-face size | FaceUpSize 顔上部サイズ | Upper-face size (uniform scale of the eye/forehead block). Up = bigger upper face. | 0.5 | FaceUp_ty sxyz 0.92/0.96/1 |
| 4 | fs_face_low_z | Lower-face | FaceLowZ 顔下部前後 | Lower-face (mouth/jaw block) depth. Up = forward. [M] | 0.5 | FaceLow_tz pz 0.024/0.0298/0.036 |
| 5 | fs_face_low_w | Lower-face/jaw width | FaceLowW 顔下部横幅 | Lower-face/jaw width (scale X) + cheek-bone X shift. Up = wider jaw line. | 0.5 | FaceLow_sx sx 0.9/1/1.1; CheekUp2_L(L/R) px 0/0/-0.025 |
| 6 | fs_chin_low_y | Under-jaw block | ChinLowY 顎下部上下 | Under-jaw block: moves down over the whole range; its scale (X wider, Y flatter, Z deeper) only changes in the upper half of the range (slider 0.5 to 1). | 0.5 | ChinLow py -0.03/-0.042/-0.06 sx 1/1/1.5 sy 1/1/0.48 sz 1/1/1.25 ; scale stays >0 only for slider in [-2, 1.92] |
| 7 | fs_chin_low_z | Under-jaw depth | ChinLowZ 顎下部奥行 | Under-jaw depth (cheek-low pair Z shift + Z scale). Default is the LOW end. Up = jaw corners move back (direction UNVERIFIED). | 0 | CheekLow_s_L(L/R) pz 0/0/-0.02 sz 1/1/1.33 |
| 8 | fs_chin_y | Chin base vertical | ChinY 顎上下 | Chin base vertical. Up = chin lower / longer face (direction UNVERIFIED). | 0.5 | Chin_Base py 0.004/0/-0.004 |
| 9 | fs_chin_w | Chin width | ChinW 顎幅 | Chin width (scale X 0.8..1.3). Up = wider chin. | 0.5 | Chin_Base sx 0.8/1/1.3 |
| 10 | fs_chin_z | Chin forward/back | ChinZ 顎前後 | Chin forward/back. Up = chin protrudes (direction UNVERIFIED). | 0.5 | Chin_Base pz -0.006/0/0.006 |
| 11 | fs_chin_tip_y | Chin-tip vertical | ChinTipY 顎先上下 | Chin-tip vertical. Up = tip lower (direction UNVERIFIED). | 0.5 | ChinTip_Base py 0.01/-0.0165/-0.032 |
| 12 | fs_chin_tip_z | Chin-tip depth | ChinTipZ 顎先前後 | Chin-tip depth. Up = tip protrudes. | 0.5 | ChinTip_Base pz 0.005/0.0174/0.037 |
| 13 | fs_chin_tip_w | Chin-tip width | ChinTipW 顎先幅 | Chin-tip width (scale X 1..7, strongly non-linear). Default is the LOW end (1.0). Up = blunt/square chin tip. | 0 | ChinTip_Base sx 1/1/7 ; scale stays >0 only for slider in [-0.167, +inf] |
| 14 | fs_cheek_bone_w | Cheek-bone | CheekBoneW 頬骨幅 | Cheek-bone (zygomatic) width (scale X 0.8..1.8) on the CheekUp2 pair. Up = wider cheek bones. | 0.5 | CheekUp2_L(L/R) sx 0.8/1/1.8 ; scale stays >0 only for slider in [-0.8, +inf] |
| 15 | fs_cheek_bone_z | Cheek-bone depth | CheekBoneZ 頬骨前後 | Cheek-bone depth (Z shift). Up = forward. | 0.5 | CheekUp2_L(L/R) pz -0.016/0/0.016 |
| 16 | fs_cheek_w | Cheek X position | CheekW 頬幅 | Cheek X position (pair). Up = moves outward/inward (direction UNVERIFIED). | 0.5 | CheekUp_s_L(L/R) px -0.04/-0.046/-0.052 |
| 17 | fs_cheek_z | Cheek depth | CheekZ 頬前後 | Cheek depth (Z shift). Up = cheek forward/fuller. | 0.5 | CheekUp_s_L(L/R) pz 0.015/0.025/0.04 |
| 18 | fs_cheek_y | Cheek vertical | CheekY 頬上下 | Cheek vertical (CheekUpBase). Up = higher. | 0.5 | CheekUpBase py -0.01/0/0.01 |
| 19 | fs_eyebrow_y | Eyebrow vertical | EyebrowY 眉毛上下 | Eyebrow vertical (+ tiny Z). Up = brows higher. | 0.5 | Mayu_L(L/R) py -0.01/0/0.005 pz -0.0015/0/0.0015 |
| 20 | fs_eyebrow_x | Eyebrow horizontal | EyebrowX 眉毛横位置 | Eyebrow horizontal. Up = toward/away from midline (direction UNVERIFIED). | 0.5 | Mayu_L(L/R) px 0.002/0/-0.002 |
| 21 | fs_eyebrow_rot_z | Eyebrow roll | EyebrowRotZ 眉毛角度Z軸 | Eyebrow roll (whole brow tilt about Z, -14..+10 deg). Up = outer end rotates (direction UNVERIFIED). | 0.5 | Mayu_L(L/R) rz -14/0/10 |
| 22 | fs_eyebrow_in_form | Inner-brow end angle | EyebrowInForm 眉毛内側形状 | Inner-brow end angle (rotZ -20..+10 deg). | 0.5 | MayuMid_s_L(L/R) rz -20/0/10 |
| 23 | fs_eyebrow_out_form | Outer-brow end angle | EyebrowOutForm 眉毛外側形状 | Outer-brow end angle (rotZ +20..-14 deg). Up = outer end droops (direction UNVERIFIED). | 0.5 | MayuTip_s_L(L/R) rz 20/0/-14 |
| 24 | fs_eyelids_up_form1 | Upper-eyelid contour point 1 height | EyelidsUpForm1 上まぶた形状１ | Upper-eyelid contour point 1 height (Eye02_s). Up = lid line higher there (more open / rounder). Which part of the lid: UNVERIFIED. | 0.5 | Eye02_s_L(L/R) py 0.005/0.0181/0.023 |
| 25 | fs_eyelids_up_form2 | Upper-eyelid contour point 2 height | EyelidsUpForm2 上まぶた形状２ | Upper-eyelid contour point 2 height (Eye03_s). | 0.5 | Eye03_s_L(L/R) py 0.0005/0.0203/0.024 |
| 26 | fs_eyelids_up_form3 | Upper-eyelid contour point 3 height | EyelidsUpForm3 上まぶた形状３ | Upper-eyelid contour point 3 height (Eye04_s). | 0.5 | Eye04_s_L(L/R) py 0.0005/0.012/0.017 |
| 27 | fs_eyelids_low_form1 | Lower-eyelid contour point 1 height | EyelidsLowForm1 下まぶた形状１ | Lower-eyelid contour point 1 height (Eye08_s). Up = lower lid goes lower (rounder / more open). | 0.5 | Eye08_s_L(L/R) py -0.0013/-0.0126/-0.015 |
| 28 | fs_eyelids_low_form2 | Lower-eyelid contour point 2 height | EyelidsLowForm2 下まぶた形状２ | Lower-eyelid contour point 2 height (Eye07_s). | 0.5 | Eye07_s_L(L/R) py -0.0084/-0.0184/-0.023 |
| 29 | fs_eyelids_low_form3 | Lower-eyelid contour point 3 height | EyelidsLowForm3 下まぶた形状３ | Lower-eyelid contour point 3 height (Eye06_s). | 0.5 | Eye06_s_L(L/R) py -0.006/-0.016/-0.02 |
| 30 | fs_eye_y | Eye block vertical | EyeY 目上下 | Eye block vertical (eye bone + cheek-up + glasses bone). Up = eyes higher. | 0.5 | Eye_tx_L(L/R) py -0.01/0/0.005; CheekUp_s_L(L/R) py 0.0015/0.00451/0.008 (+1 bones) |
| 31 | fs_eye_x | Eye spacing | EyeX 目横位置 | Eye spacing (X of eye bone pair). Up = eyes move toward/away from midline (direction UNVERIFIED). | 0.5 | Eye_rz_L(L/R) px 0.014/0/-0.002 |
| 32 | fs_eye_z | Eye depth | EyeZ 目前後 | Eye depth. Up = eyes more forward (protruding). | 0.5 | Eye_tz pz 0.053/0.0586/0.064 |
| 33 | fs_eye_tilt | Eye tilt/roll | EyeTilt 目の角度 | Eye tilt/roll (rotZ 7..-7 deg) + iris texture rotation +-0.02. SetShapeFaceValue calls ChangeSettingEyeTilt() automatically (ChaControl.cs:5212-5235). Up = outer corner up/down (direction UNVERIFIED). | 0.5 | Eye_tx_L(L/R) rz 7/0/-7 |
| 34 | fs_eye_h | Eye height | EyeH 目の縦幅 | Eye height (scale Y 0.8..1.1). Up = taller eye opening. | 0.5 | Eye_rz_L(L/R) sy 0.8/1/1.1 |
| 35 | fs_eye_w | Eye width | EyeW 目の横幅 | Eye width (scale X 0.9..1.1). Up = wider eye. | 0.5 | Eye_rz_L(L/R) sx 0.9/1/1.1 |
| 36 | fs_eye_in_x | Inner eye-corner X | EyeInX 目頭左右位置 | Inner eye-corner X (Eye01_s). Up = inner corner moves toward/away from nose (direction UNVERIFIED). | 0.5 | Eye01_s_L(L/R) px 0.03/0.0237/0.02 |
| 37 | fs_eye_out_y | Outer eye-corner Y | EyeOutY 目尻上下位置 | Outer eye-corner Y (Eye05_s). Up = outer corner higher (up-slanted look, direction UNVERIFIED). | 0.5 | Eye05_s_L(L/R) py -0.013/-0.00241/0.005 |
| 38 | fs_nose_tip_h | Nose-tip height | NoseTipH 鼻先高さ | Nose-tip height = protrusion forward (pz). Up = longer, more protruding nose tip. | 0.5 | Nose_tip pz -0.0035/0.00916/0.0225 |
| 39 | fs_nose_y | Nose vertical position | NoseY 鼻上下 | Nose vertical position (+ small Z). Up = nose moves up (direction UNVERIFIED). | 0.5 | NoseBase_rx py -0.006/0/0.01 pz -0.001/0/0.0029 |
| 40 | fs_nose_bridge_h | Nose-bridge height | NoseBridgeH 鼻筋高さ | Nose-bridge height = protrusion forward (pz). Up = higher bridge. | 0.5 | NoseBridge_rx pz -0.00952/1.98e-5/0.0155 |
| 41 | fs_mouth_y | Mouth vertical | MouthY 口上下 | Mouth vertical (+ Z). Up = mouth higher. [M] | 0 | MouthBase_ty py -0.0179/-0.0179/-0.0119 pz 0.0494/0.0494/0.0534 |
| 42 | fs_mouth_w | Mouth width | MouthW 口横幅 | Mouth width (both corner bones X). Up = wider mouth. [M] | 0 | Mouth_L(L/R) px -0.006/-0.006/-0.024 |
| 43 | fs_mouth_z | Mouth depth | MouthZ 口前後 | Mouth depth (Z). Up = forward. [M] | 0.5 | MouthBase_rx pz -0.003/0/0.003 |
| 44 | fs_mouth_up_form | Upper-lip protrusion/thickness | MouthUpForm 口形状上 | Upper-lip protrusion/thickness (Z). Up = fuller upper lip. [M] | 0 | Mouthup pz 0.00679/0.00679/0.012 |
| 45 | fs_mouth_low_form | Lower-lip protrusion/thickness | MouthLowForm 口形状下 | Lower-lip protrusion/thickness (Z). Up = fuller lower lip. [M] | 0 | MouthLow pz 0.0031/0.0031/0.01 |
| 46 | fs_mouth_corner_form | Mouth-corner height | MouthCornerForm 口形状口角 | Mouth-corner height (Y of corner bones). Up = corners up/down (direction UNVERIFIED). [M] | 0.5 | Mouth_L(L/R) py -0.003/0/0.003 |
| 47 | fs_ear_size | Ear size | EarSize 耳サイズ | Ear size (uniform scale 0.8..1.2). | 0.5 | EarBase_ry_L(L/R) sxyz 0.8/1/1.2 |
| 48 | fs_ear_rot_y | Ear yaw | EarRotY 耳角度Y軸 | Ear yaw (rotY +29.5..-3.9 deg). Up = ears flatter/more flared (direction UNVERIFIED). | 0.5 | EarBase_ry_L(L/R) ry 29.5/0/-3.91 |
| 49 | fs_ear_rot_z | Ear roll | EarRotZ 耳角度Z軸 | Ear roll (rotZ +10.4..-12 deg). Up = top of ear tilts (direction UNVERIFIED). | 0.5 | EarBase_ry_L(L/R) rz 10.4/0/-12 |
| 50 | fs_ear_up_form | Upper-ear shape | EarUpForm 耳上部形状 | Upper-ear shape: top of ear stretches into a point (UpEar bone moves up/out and scale 1->0.1). Default is the LOW end. Up = elf-like pointed ear. | 0 | EarUp_L(L/R) px -0.02/-0.02/-0.06 py 0.0252/0.0252/0.08 sxyz 1/1/0.1 ; scale stays >0 only for slider in [-inf, 1.11] |
| 51 | fs_ear_low_form | Ear-lobe length | EarLowForm 耳下部形状 | Ear-lobe length (EarLow Y). Default is the LOW end. Up = longer lobe. | 0 | EarLow_L(L/R) py -0.0225/-0.0225/-0.04 |

Masks and overrides that can hide a face edit: `disableMouthShapeMask` (above; set only by `FaceListCtrl.cs:138` for mouth patterns 21-22 and `Manager/Game.cs:817`, Maker use UNVERIFIED, P6); index 33 also drives `_rotation` through `ChangeSettingEyeTilt()`, which `SetShapeFaceValue` calls automatically but `UpdateShapeFaceValueFromCustomInfo()` (5236, bulk) does NOT. Init versus mask default: `cf_faceInitValue` and `cf_MouthShapeDefault` row 0 (rows 0 and 1 are equal; row 2 is used for headId 201) differ only at index 41 (init 0, mask default 0.5): visibly different, MouthBase_ty py -0.0179 -> -0.0149 (the mouth bone sits 3 mm higher while the mask is active).

## 4. Body shape table (`shapeValueBody`, 44 values, `BodyShapeIdx`)

Same column meaning as section 3 (including the direction caveat); defaults are all 0.5, so slider 0.5 = key 12 (identity pose); magnitudes are from `cf_anmShapeBody` (female). Bones named `*_aid*`, `cf_a_hit_*` (collision shapes) and `cf_a_sk_*` (skirt) are secondary correctives counted in the "(+N ...)" note. `[B]` = bust/nipple mask index (`cf_BustShapeMaskID` = indices 5..13; the H-scene can disable them through `DisableShapeBust/Nip`, `HandCtrl.cs:2649-2658`, `YureCtrl.cs:191/196`; not used by the Maker, UNVERIFIED). Accessors: get `chaCtrl.GetShapeBodyValue(idx)` (5432), set `chaCtrl.SetShapeBodyValue(idx, v)` (hiPoly remap and male index-0 rule apply, 2.1). Refresh flags: 7.3.

| idx | id | display name | enum / JP | visual effect (AI-facing) | default | bones: slider 0 / default / 1 |
|---|---|---|---|---|---|---|
| 0 | bs_height | Whole-body scale | Height 身長 | Whole-body scale (height + height_aid, uniform 0.84..1.0; default 0.5 = 0.92). Up = taller. Male: forced (0.6, or 1.0 if exType!=0). | 0.5 | height sxyz 0.84/0.92/1 (+1 corrective/hit/skirt bones) |
| 1 | bs_head_size | Head size relative to body | HeadSize 頭サイズ | Head size relative to body (uniform scale 0.86..1.02). Up = bigger head. | 0.5 | head sxyz 0.86/0.936/1.02 |
| 2 | bs_neck_w | Neck width | NeckW 首周り幅 | Neck width (scale X 0.65..1.4). Up = thicker neck. | 0.5 | neck sx 0.65/1/1.4 ; scale stays >0 only for slider in [-0.867, +inf] |
| 3 | bs_neck_z | Neck depth | NeckZ 首周り奥 | Neck depth (scale Z 0.65..1.4 + Z shift). | 0.5 | neck sz 0.65/1/1.4 ; scale stays >0 only for slider in [-0.867, +inf] |
| 4 | bs_bust_size | Breast size | BustSize 胸サイズ | Breast size: lower half 0.7->1.0 shrinks bust01 (+ nipple), upper half grows bust02 to 2x/2.2x. Non-linear. Up = bigger bust. Also drives BustNormal blend (LateUpdateForce) only below 0.5. | 0.5 | bust01_size py 0.0035/0.0027/-0.015 pz 0.055/0.0455/0.037 rx -12/-6/6 sx 0.7/1/1 sy 0.7/1/1 sz 0.6/1/1; bust02_size py 0/0/-0.02 pz 0.04/0.029/0.0711 rx 0/0/-6 sx 0.72/1/2 sy 0.72/1/2 sz 0.5/1/2.2 (+2 corrective/hit/skirt bones) ; scale stays >0 only for slider in [-0.176, 1.6] |
| 5 | bs_bust_y | Breast vertical position | BustY 胸上下位置 | Breast vertical position (bust_ty). Up = bust higher. [B] | 0.5 | bust_ty py -0.015/0/0.02 pz 0.001/0/-0.001 |
| 6 | bs_bust_rot_x | Breast opening angle | BustRotX 胸の左右開き | Breast opening angle (yaw of both bust bones, mirrored). Up = breasts point more outward (direction UNVERIFIED). [B] | 0.5 | bust_L_ry ry -6.04/-21/-36; bust_R_ry ry 6.04/21/36 |
| 7 | bs_bust_x | Breast lateral position | BustX 胸の左右位置 | Breast lateral position (mirrored). Up = bust further apart (direction UNVERIFIED). [B] | 0.5 | bust_L_tx px -0.045/-0.0576/-0.07; bust_R_tx px 0.045/0.0576/0.07 |
| 8 | bs_bust_rot_y | Breast pitch | BustRotY 胸上下角度 | Breast pitch (rotX +10..-10 deg + Z). Up = tilts up/down (direction UNVERIFIED). [B] | 0.5 | bust_rx pz 0.01/0/0.005 rx 10/0/-10 |
| 9 | bs_bust_sharp | Breast pointedness | BustSharp 胸の尖り | Breast pointedness (scale 1.05->0.9, Z 0.85->0.7 + Z shift). Up = flatter/less conical (direction UNVERIFIED). [B] | 0.5 | bust_tz pz -0.01/0/0.01 sx 1.05/1/0.9 sy 1.05/1/0.9 sz 0.85/1/0.7 (+1 corrective/hit/skirt bones) |
| 10 | bs_bust_form | Breast shape | BustForm 胸形状 | Breast shape (bust01/02 shape1 scale X/Y 1.2->0.5). Round vs. flat/droopy (direction UNVERIFIED). [B] | 0.5 | bust01_shape1 px 0.005/0/0.01 ry -8/0/0 sx 1.2/1/0.5 sy 1.2/1/0.5; bust02_shape1 px 0/0/-0.001 pz -0.001/0/-0.02 sx 0.85/1/1.3 sy 0.85/1/1.3 sz 1.1/1/1.4 ; scale stays >0 only for slider in [-1.89, 1.71] |
| 11 | bs_areola_bulge | Areola puffiness | AreolaBulge 乳輪の膨らみ | Areola puffiness (scale 1->1.8, Z 1->3.4). Up = bulging areola. [B] | 0.5 | bnip01 pz 0.01/0.0145/0.019 sx 1/1.4/1.8 sy 1/1.4/1.8 sz 1/2.2/3.4; bnip015_size sy 1/0.8/0.6 sz 1/2.5/4 ; scale stays >0 only for slider in [-0.333, 2.5] |
| 12 | bs_nip_weight | Nipple thickness | NipWeight 乳首太さ | Nipple thickness (bnip02_size scale Y 0.7..1.3). Up = thicker nipple. [B] | 0.5 | bnip02_size sy 0.7/1/1.3 |
| 13 | bs_nip_stand | Nipple erection | NipStand 乳首立ち | Nipple erection (scale 1->1.7 + forward). Overridden by status.nipStandRate (Lerp to 1). [B] | 0.5 | bnip02 pz 0/0.003/0.014 sxyz 1/1.1/1.7; bnipacc_stand pz 0/-0.0015/-0.003 |
| 14 | bs_body_shoulder_w | Shoulder-girdle/upper-chest width | BodyShoulderW 胴体肩周り幅 | Shoulder-girdle/upper-chest width (spine03 scale X 0.88..1.15; moves arm/shoulder aids). Up = wider. | 0.5 | spine03 sx 0.88/1/1.15 (+5 corrective/hit/skirt bones) |
| 15 | bs_body_shoulder_z | Shoulder-girdle/upper-chest depth | BodyShoulderZ 胴体肩周り奥 | Shoulder-girdle/upper-chest depth (spine03 scale Z 0.82..1.22). | 0.5 | spine03 sz 0.82/1/1.22 (+6 corrective/hit/skirt bones) |
| 16 | bs_body_up_w | Ribcage width | BodyUpW 胴体上幅 | Ribcage width (spine02 scale X 0.88..1.35). | 0.5 | spine02 sx 0.88/1/1.35 (+1 corrective/hit/skirt bones) |
| 17 | bs_body_up_z | Ribcage depth | BodyUpZ 胴体上奥 | Ribcage depth (spine02 scale Z 0.85..1.32 + Z shift). | 0.5 | spine02 pz 0/0/-0.012 sz 0.85/1/1.32 (+2 corrective/hit/skirt bones) |
| 18 | bs_body_low_w | Lower-torso/waist width | BodyLowW 胴体下幅 | Lower-torso/waist width (spine01 scale X 0.88..1.6). | 0.5 | spine01 sx 0.88/1/1.6 (+1 corrective/hit/skirt bones) |
| 19 | bs_body_low_z | Lower-torso/waist depth | BodyLowZ 胴体下奥 | Lower-torso/waist depth (spine01 scale Z 0.92..1.45). | 0.5 | spine01 pz 0.003/0/-0.015 sz 0.92/1/1.45 (+3 corrective/hit/skirt bones) |
| 20 | bs_waist_y | Waist height | WaistY ウエスト位置 | Waist height (spine01 Y -0.02..+0.04). Up = waist higher (shorter legs ratio, direction UNVERIFIED). | 0.5 | spine01 py -0.02/0/0.04 (+1 corrective/hit/skirt bones) |
| 21 | bs_belly | Belly protrusion | Belly 腹部 | Belly protrusion (berry bone Y/Z shift, scale Y 1..1.2, Z 0.92..1.15). Up = bigger belly. | 0.5 | berry py 0.002/0/-0.002 pz -0.012/0/0.01 rx -1/0/4 sx 0.95/1/1.03 sy 1/1/1.2 sz 0.92/1/1.15 (+6 corrective/hit/skirt bones) |
| 22 | bs_waist_up_w | Upper-hip width | WaistUpW 腰上幅 | Upper-hip width (waist01 scale X 0.82..1.35). Up = wider. | 0.5 | waist01 sx 0.82/1/1.35 (+7 corrective/hit/skirt bones) |
| 23 | bs_waist_up_z | Upper-hip depth | WaistUpZ 腰上奥 | Upper-hip depth (waist01 scale Z 0.85..1.4). | 0.5 | waist01 pz 0/0/-0.01 sz 0.85/1/1.4 (+9 corrective/hit/skirt bones) |
| 24 | bs_waist_low_w | Lower-hip width | WaistLowW 腰下幅 | Lower-hip width (waist02 scale X 0.82..1.35; also thigh aid). Up = wider. Maker slider is on SliderUnlocker blacklist (stays 0..1). | 0.5 | waist02 sx 0.82/1/1.35 (+9 corrective/hit/skirt bones) |
| 25 | bs_waist_low_z | Lower-hip depth | WaistLowZ 腰下奥 | Lower-hip depth (waist02 scale Z 0.9..1.25). | 0.5 | waist02 pz 0.007/0/-0.004 sz 0.9/1/1.25; dan pz 0.01/0.02/0.03 (+9 corrective/hit/skirt bones) |
| 26 | bs_hip | Buttock size | Hip 尻 | Buttock size (siri uniform scale 0.9..1.3). Up = bigger butt. | 0.5 | siri pz 0.003/0/-0.006 sxyz 0.9/1/1.3 (+2 corrective/hit/skirt bones) |
| 27 | bs_hip_rot_x | Buttock angle/lift | HipRotX 尻角度 | Buttock angle/lift (rotX 2..10 deg, Y -0.02..+0.03). Up = lifted/rotated (direction UNVERIFIED). | 0.5 | siri py -0.02/0/0.03 rx 2/0/10 (+2 corrective/hit/skirt bones) |
| 28 | bs_thigh_up_w | Upper-thigh width | ThighUpW 太もも上幅 | Upper-thigh width (thigh01 scale X 0.9..1.25, + blend bones). Up = wider thighs. | 0.5 | thigh01_L px 0.01/0/-0.015 rz 1/0/3 sx 0.9/1/1.25; thigh02_L_blend01 px 0.01/0/-0.01 sx 0.9/1/1.25 (+2 corrective/hit/skirt bones) |
| 29 | bs_thigh_up_z | Upper-thigh depth | ThighUpZ 太もも上奥 | Upper-thigh depth (thigh01 scale Z 0.9..1.35). | 0.5 | thigh01_L pz 0/0/-0.015 sz 0.9/1/1.35; thigh02_L_blend01 pz 0/0/-0.005 sz 0.9/1/1.25 (+2 corrective/hit/skirt bones) |
| 30 | bs_thigh_low_w | Lower-thigh width | ThighLowW 太もも下幅 | Lower-thigh width (thigh03 scale X 0.9..1.7). | 0.5 | thigh02_L_blend03 sx 0.9/1/1.18; thigh03_L px 0.002/0/-0.004 sx 0.9/1/1.7 |
| 31 | bs_thigh_low_z | Lower-thigh depth | ThighLowZ 太もも下奥 | Lower-thigh depth (thigh03 scale Z 0.9..1.6). | 0.5 | thigh02_L_blend03 pz 0/0/-0.005 sz 0.9/1/1.18; thigh03_L pz 0/0/-0.01 sz 0.9/1/1.6 |
| 32 | bs_knee_low_w | Shin-top | KneeLowW 膝下幅 | Shin-top (below knee) width (leg01 scale X 0.85..1.6). | 0.5 | leg01_L sx 0.85/1/1.6 |
| 33 | bs_knee_low_z | Shin-top depth | KneeLowZ 膝下奥 | Shin-top depth (leg01 scale Z 0.85..1.6). | 0.5 | leg01_L pz 0/0/0.003 sz 0.85/1/1.6 |
| 34 | bs_calf | Calf | Calf ふくらはぎ | Calf (leg02 scale X 0.82..1.5, Z 0.85..1.4, Y shift). Up = fuller calf. | 0.5 | leg02_L py -0.005/0/-0.033 pz 0.005/0/0.003 sx 0.82/1/1.5 sz 0.85/1/1.4 |
| 35 | bs_ankle_w | Ankle width | AnkleW 足首幅 | Ankle width (leg03 scale X 0.85..1.5). | 0.5 | leg03 sx 0.85/1/1.5 |
| 36 | bs_ankle_z | Ankle depth | AnkleZ 足首奥 | Ankle depth (leg03 scale Z 0.8..1.4). | 0.5 | leg03 sz 0.8/1/1.4 |
| 37 | bs_shoulder_w | Shoulder width | ShoulderW 肩幅 | Shoulder width (shoulder bone scale X 1..1.4 upper half, scale Y 0.8..1.38). Up = broader shoulders. | 0.5 | shoulder py 0/0/0.005 sx 1/1/1.4 sy 0.8/1/1.38 (+2 corrective/hit/skirt bones) |
| 38 | bs_shoulder_z | Shoulder depth | ShoulderZ 肩奥 | Shoulder depth (shoulder scale Z 0.8..1.35). | 0.5 | shoulder sz 0.8/1/1.35 (+1 corrective/hit/skirt bones) |
| 39 | bs_arm_up_w | Upper-arm thickness, width axis | ArmUpW 上腕幅 | Upper-arm thickness, width axis (arm02 scale Y 0.8..1.6 + blends). Up = thicker. | 0.5 | arm02 py 0/0/0.01 sy 0.8/1/1.6; arm03_blend01 sy 0.9/1/1.3 (+1 corrective/hit/skirt bones) |
| 40 | bs_arm_up_z | Upper-arm thickness, depth axis | ArmUpZ 上腕奥 | Upper-arm thickness, depth axis (arm02 scale Z 0.8..1.6). | 0.5 | arm02 pz 0/0/0.005 sz 0.8/1/1.6; arm03_blend01 sz 0.9/1/1.3 (+1 corrective/hit/skirt bones) |
| 41 | bs_elbow_w | Elbow/forearm-top thickness, width | ElbowW 肘周り幅 | Elbow/forearm-top thickness, width (farm01 scale Y 0.8..1.5). | 0.5 | farm01 sy 0.8/1/1.5; farm02_blend01 sy 0.9/1/1.3 (+1 corrective/hit/skirt bones) |
| 42 | bs_elbow_z | Elbow/forearm-top thickness, depth | ElbowZ 肘周り奥 | Elbow/forearm-top thickness, depth (farm01 scale Z 0.8..1.5). | 0.5 | farm01 sz 0.8/1/1.5; farm02_blend01 sz 0.9/1/1.3 (+1 corrective/hit/skirt bones) |
| 43 | bs_arm_low | Forearm/wrist thickness | ArmLow 前腕 | Forearm/wrist thickness (farm03 scale Y,Z 0.8..1.3). Up = thicker. | 0.5 | farm03 sy 0.8/1/1.3 sz 0.8/1/1.3; farm02_blend03 sy 0.9/1/1.3 sz 0.9/1/1.3 |

### 4.1 Bust, nipple, areola specifics (V unless marked)

- Bust size is index 4 (`GetBustSizeKind()` buckets it at 0.33 / 0.66, ChaFileCustom.cs). Below 0.5 `LateUpdateForce` also blends `BustNormal.Blend(rate)` (623-635). Indices 5-10 shape the breast (position, spread, tilt, point, form); 11 areola bulge, 12 nipple thickness, 13 nipple erection.
- Mask positions (`ChaFileDefine`): `cf_BustShapeMaskID = {5..13}`; `cf_ShapeMaskBust = {0..5}` (= indices 5-10), `cf_ShapeMaskNip = {6,7}` (= 11, 12), `cf_ShapeMaskNipStand = 8` (= 13). `cf_CategoryWaist = {18,19,22,23,24,25}` is a separate waist group.
- `areolaSize` (field, default 0.5) is a different control from index 11: it scales the areola texture (`_nipsize`), index 11 bulges the mesh bones. Nipple colour, shine and texture are `nipColor` / `nipGlossPower` / `nipId`.
- Runtime overrides that hide edits: `status.nipStandRate` is mixed into index 13 (`Lerp(value, 1, nipStandRate)`), `status.skinTuyaRate` mixes into `skinGlossPower`, `status.hohoAkaRate` (`ChangeHohoAkaRate(float)` 6306) adds blush independent of makeup. All default to 0 (ChaFileStatus.cs:275-281) and are H-scene driven; read them before judging a screenshot (P6).
- `bustSoftness` / `bustWeight` change dynamic-bone parameters, so they mostly show only in motion or as droop; the exact mapping was not read (UNVERIFIED).

## 5. Non-shape parameters: apply matrix (the registry rows for everything except shapes)

Cost classes: NONE shape setter (applied in LateUpdate); MAT existing-material property or single texture swap by `ChangeSetting*`; TEX composite texture rebuild (6.2); HEAD `ChangeHead`/`Reload` (6.3). `needs_rebuild` is true for TEX and HEAD. `ui` = `CustomBase.updateCvs<Name>` refresh flag (7.3). Types: `id` = list ID validated against 1.7; `f01` = float 0..1 (saturates visually, clamp); `color` = Color r,g,b,a 0..1 (alpha semantics per field UNVERIFIED: expected opacity for makeup, paint, sunburn, mole; unknown for the rest). Where a row lists several fields they are separate registry ids with the suffixes shown.

| id | field | type, default | visual effect (AI-facing) | apply after write | cost | ui |
|---|---|---|---|---|---|---|
| `head_type` | `F.headId` | id bo_head, 0 | base head mesh: overall face proportions; changes what every `fs_*` slider does | `ChangeHead(id, false)`, see 6.3 | HEAD | FaceAll |
| `face_detail_id`, `face_detail_power` | `F.detailId`, `F.detailPower` | id, 0; f01, 0 | fine skin detail overlay on the face (pores, lines), 0 = clean | `ChangeSettingFaceDetail()`, `ChangeSettingFaceDetailPower()` | MAT | FaceAll |
| `cheek_gloss` | `F.cheekGlossPower` | f01, 0 | shine on the cheeks, 0 = matte | `ChangeSettingCheekGlossPower()` | MAT | Cheek |
| `eyebrow_id`, `eyebrow_color` | `F.eyebrowId`, `F.eyebrowColor` | id, 0; color, white | eyebrow style (thickness, arch, taper) and colour; the Maker's colour handler also couples hair/underhair colour (UNVERIFIED) | `ChangeSettingEyebrow()`, `ChangeSettingEyebrowColor()` | MAT | Eyebrow |
| `eyebrow_in_front`, `eyes_in_front` | `F.foregroundEyebrow`, `F.foregroundEyes` | byte 0..2, 0 | 2 = brows/eyes visible through the fringe, 1 = fringe covers them, 0 = global setting | `SetForegroundEyesAndEyebrow()` | MAT | Eyebrow, Eye02 |
| `nose_id` | `F.noseId` | id, 0 | nose shading/outline style | `ChangeSettingNose()` | MAT | Nose |
| `eyeline_up_id`, `eyeline_down_id` | `F.eyelineUpId`, `F.eyelineDownId` | id, 0 | upper / lower lash-line (eyeliner) style | `ChangeSettingEyelineUp()`, `ChangeSettingEyelineDown()` | MAT | Eye01 |
| `eyeline_color` | `F.eyelineColor` | color, white | colour of both lash lines | `ChangeSettingEyelineColor()` | MAT | Eye01 |
| `white_id`, `white_base_color`, `white_sub_color` | `F.whiteId`, `F.whiteBaseColor`, `F.whiteSubColor` | id, 0; color, white | sclera style (shading, veins) and its two tints | `ChangeSettingWhiteOfEye(true,false)` for id; `(false,true)` for colours | MAT | Eye02 |
| `pupil_l_id`, `pupil_r_id` | `F.pupil[0].id`, `F.pupil[1].id` | id mt_eye, 0 | iris/pupil pattern, per eye | `ChangeSettingEye(0 or 1, true,false,false)` | MAT | Eye02 |
| `pupil_{l,r}_base_color`, `pupil_{l,r}_sub_color` | `F.pupil[k].baseColor/.subColor` | color, black / white | main iris colour and the second colour blended in by the gradient | `ChangeSettingEye(k, false,false,true)` | MAT | Eye02 |
| `pupil_{l,r}_grad_mask_id` | `F.pupil[k].gradMaskId` | id mt_eye_gradation, 0 | shape of the gradient inside the iris | `ChangeSettingEye(k, false,true,false)` | MAT | Eye02 |
| `pupil_{l,r}_grad_blend`, `_grad_offset_y`, `_grad_scale` | `F.pupil[k].gradBlend/.gradOffsetY/.gradScale` | f01, 0 | gradient strength, vertical shift, size | `ChangeSettingEye(k, false,false,true)` | MAT | Eye02 |
| `pupil_width`, `pupil_height` | `F.pupilWidth`, `F.pupilHeight` | f01, 0.9 | iris width / height, both eyes (expect higher = larger iris, direction UNVERIFIED, P9) | `ChangeSettingEyeScaleWidth()`, `ChangeSettingEyeScaleHeight()` | MAT | Eye02 |
| `pupil_x`, `pupil_y` | `F.pupilX`, `F.pupilY` | f01, 0.5 | iris position inside the eye white | `ChangeSettingEyePosX()`, `ChangeSettingEyePosY()` | MAT | Eye02 |
| `hl_up_id`, `hl_up_color`, `hl_up_y` | `F.hlUpId`, `F.hlUpColor`, `F.hlUpY` | id 410, 0; color, white; f01, 0.5 | main eye sparkle: shape, colour, vertical position | `ChangeSettingEyeHiUp()`, `...HiUpColor()`, `ChangeSettingEyeHLUpPosY()` | MAT | Eye02 |
| `hl_down_id`, `hl_down_color`, `hl_down_y` | `F.hlDownId`, `F.hlDownColor`, `F.hlDownY` | id 411, 0; color, white; f01, 0.5 | secondary (lower) sparkle, same three | `ChangeSettingEyeHiDown()`, `...HiDownColor()`, `ChangeSettingEyeHLDownPosY()` | MAT | Eye02 |
| `lip_line_id`, `lip_line_color` | `F.lipLineId`, `F.lipLineColor` | id 404, 0; color, white | lip outline decal under the lips | face tex+colour kind LipLine | TEX | Mouth |
| `lip_gloss` | `F.lipGlossPower` | f01, 0 | lip shine | `ChangeSettingLipGlossPower()` | MAT | Mouth |
| `double_tooth` | `F.doubleTooth` | bool, false | snaggle tooth visible when the mouth is open | `VisibleDoubleTooth()` | MAT | Mouth |
| `mole_id`, `mole_color` | `F.moleId`, `F.moleColor` | id 415, 0; color, white | mole decal | face tex+colour kind Mole | TEX | Mole |
| `mole_x`, `mole_y`, `mole_size` | `F.moleLayout.x/.y/.w` | f01, 0.5 / 0.5 / 0.5 | mole position and size (x,y: slider direction UNVERIFIED) | face layout kind Mole | TEX | Mole |
| `mk_eyeshadow_id`, `mk_eyeshadow_color` | `M.eyeshadowId`, `M.eyeshadowColor` | id 401, 0; color, white | eyeshadow style and colour | `ChangeSettingEyeShadow()`, `ChangeSettingEyeShadowColor()` | MAT | BaseMakeup |
| `mk_cheek_id`, `mk_cheek_color` | `M.cheekId`, `M.cheekColor` | id 402, 0; color, white | blush decal | face tex+colour kind Cheek | TEX | BaseMakeup |
| `mk_lip_id`, `mk_lip_color` | `M.lipId`, `M.lipColor` | id 403, 0; color, white | lipstick | `ChangeSettingLip()`, `ChangeSettingLipColor()` | MAT | BaseMakeup |
| `mk_paint{1,2}_id`, `_color` | `M.paintId[k]`, `M.paintColor[k]` | id 405, 0; color, white | face-paint decals (stripes, stickers) | face tex+colour kind Paint01/02 | TEX | BaseMakeup |
| `mk_paint{1,2}_layout` | `M.paintLayout[k]` (x,y,z,w) | f01 x4, 0.5/0.5/0.5/0.7 | decal position (x,y); z and w mapped `Lerp(1,-1)` and `Lerp(-8,0.7)` (rotation/size roles UNVERIFIED) | face layout kind Paint01/02 | TEX | BaseMakeup |
| `skin_main_color`, `skin_sub_color` | `B.skinMainColor`, `B.skinSubColor` | color, white | overall skin tone (face AND body); sub = secondary tint through a mask (regions UNVERIFIED) | face colour flags + `CreateFaceTexture` + `SetFaceBaseMaterial`, then body colour flags + `CreateBodyTexture` + `SetBodyBaseMaterial` | TEX | BodyAll |
| `skin_gloss` | `B.skinGlossPower` | f01, 0 | skin shine | `ChangeSettingSkinGlossPower()` | MAT | BodyAll |
| `body_detail_id`, `body_detail_power` | `B.detailId`, `B.detailPower` | id 420, 0; f01, 0 | body skin detail overlay and strength | `ChangeSettingBodyDetail()`, `ChangeSettingBodyDetailPower()` | MAT | BodyAll |
| `body_outline` | `B.drawAddLine` | bool, true | extra body outline lines | `VisibleAddBodyLine()` | MAT | BodyAll |
| `body_type_bone` | `B.typeBone` | int, 0 | proportion preset (head scale base, correctives), UNVERIFIED meaning | write, then `chaCtrl.updateShape = true` | NONE | BodyAll |
| `sunburn_id`, `sunburn_color` | `B.sunburnId`, `B.sunburnColor` | id 422, 0; color, white | tan-line pattern and colour | body tex+colour kind Sunburn | TEX | Sunburn |
| `tattoo{1,2}_id`, `_color` | `B.paintId[k]`, `B.paintColor[k]` | id 421, 0; color, white | body-paint (tattoo-like) pattern and colour | body tex+colour kind Paint01/02 | TEX | BodyPaint |
| `tattoo{1,2}_layout_id` | `B.paintLayoutId[k]` | id bodypaint_layout 3, 0 | placement preset | `B.paintLayout[k] = chaCtrl.GetLayoutInfo(id)` (5115) then body layout flags | TEX | BodyPaint |
| `tattoo{1,2}_layout` | `B.paintLayout[k]` | f01 x4, 0.5 | fine placement (x,y position inside the preset rectangle; z,w roles UNVERIFIED) | body layout kind Paint01/02 | TEX | BodyPaint |
| `nip_id`, `nip_color`, `nip_gloss` | `B.nipId`, `B.nipColor`, `B.nipGlossPower` | id 423, 0; color, white; f01, 0.5 | nipple/areola texture, colour, shine | `ChangeSettingNip()`, `ChangeSettingNipColor()`, `ChangeSettingNipGlossPower()` | MAT | Breast |
| `areola_size` | `B.areolaSize` | f01, 0.5 | areola diameter | `ChangeSettingAreolaSize()` | MAT | Breast |
| `bust_softness`, `bust_weight` | `B.bustSoftness`, `B.bustWeight` | f01, 0.5 | breast physics softness / gravity droop | `ChangeBustSoftness(float)` + `UpdateBustSoftness()`; `ChangeBustGravity(float)` + `UpdateBustGravity()` (whether `Change*` writes the field: UNVERIFIED, write the field yourself) | MAT | Breast |
| `underhair_id`, `underhair_color` | `B.underhairId`, `B.underhairColor` | id 424, 0; color, white | lower-body hair style and colour | `ChangeSettingUnderhair()`, `ChangeSettingUnderhairColor()` | MAT | Underhair |
| `nail_color`, `nail_gloss` | `B.nailColor`, `B.nailGlossPower` | color, white; f01, 0.5 | nail colour and shine | body colour kind Nail + `CreateBodyTexture` + `SetBodyBaseMaterial`; `ChangeSettingNailGlossPower()` | TEX / MAT | Nail |

Masked by (effect hidden or altered by something other than the field): `skin_gloss` <- `status.skinTuyaRate`; `bs_nip_stand` <- `status.nipStandRate`; blush from `status.hohoAkaRate` adds to `mk_cheek_*`; `hl_*` hidden while `status.hideEyesHighlight` (`HideEyeHighlight(bool)`, 5704); tears and sweat overlays from `status.tearsLv` / `siruLv`; `fs` idx 4 and 41-46 <- `status.disableMouthShapeMask`; `bs` idx 5-13 <- `status.disableBustShapeMask` (H-scene only); every `mk_*` <- `nowCoordinate.enableMakeup` (8.3); `eyes_in_front` / `eyebrow_in_front` = 0 <- `Config.EtcData` (P7); `eyeshadow` alpha zeroed for gag eyes; `pupil_*` and `hl_*` are also affected by the current eye pattern/expression the Maker previews (UNVERIFIED).

## 6. Live update mechanism

### 6.1 What each class costs

- Shape setters: write an array cell and evaluate one `ChangeValue` (a few bone lookups). Cheap; visible after the next `LateUpdateForce` (2.1). Call per index; do not bulk-write the array (6.4).
- `ChangeSetting*()` methods: re-read the field and set material properties or swap one texture from an asset bundle. Cheap for colours, moderate when an ID changes (asset load). Synchronous.
- Composite texture rebuild: flags then `CreateFaceTexture()` (3693-3889) / `CreateBodyTexture()` (4801-4970), then `SetFaceBaseMaterial()` (4475) / `SetBodyBaseMaterial()` (5140). Synchronous GPU blits on the main thread; moderate. Timings not measured (P12).
- Head change: `ChangeHead` destroys and rebuilds the head object, re-inits shapes, rebuilds the face texture and re-applies all face settings. `Reload` re-applies everything. Heavy; may hitch (also `Resources.UnloadUnusedAssets(); GC.Collect()` when `Character.enableCharaLoadGCClear`, 7037).

### 6.2 Composite texture flag API (V, ChaControl.cs)

```csharp
public void AddUpdateCMFaceTexFlags  (bool inpBase, bool inpSub, bool inpPaint01, bool inpPaint02, bool inpCheek, bool inpLipLine, bool inpMole)  // 3610
public void AddUpdateCMFaceColorFlags(bool inpBase, bool inpSub, bool inpPaint01, bool inpPaint02, bool inpCheek, bool inpLipLine, bool inpMole)  // 3643
public void AddUpdateCMFaceLayoutFlags(bool inpPaint01, bool inpPaint02, bool inpMole)                                                              // 3676
public void AddUpdateCMBodyTexFlags  (bool inpBase, bool inpSub, bool inpPaint01, bool inpPaint02, bool inpSunburn)                                 // 4734
public void AddUpdateCMBodyColorFlags(bool inpBase, bool inpSub, bool inpPaint01, bool inpPaint02, bool inpSunburn, bool inpNail)                   // 4759
public void AddUpdateCMBodyLayoutFlags(bool inpPaint01, bool inpPaint02)                                                                            // 4788
```

Flags are OR-ed into `updateCMFaceTex/Color/Layout[]` and `updateCMBodyTex/Color/Layout[]`, indexed by `FaceTexKind` (Base 0, Sub 1, Paint01 2, Paint02 3, Cheek 4, LipLine 5, Mole 6; 9862) and `BodyTexKind` (Base 0, Sub 1, Paint01 2, Paint02 3, Sunburn 4, Nail 5; 9881). A texture change needs the Tex flag, a colour change the Color flag, a position change the Layout flag. Passing all-true is always correct (only slower) and is exactly what `ChangeHeadAsync` does (7194-7197). Sequence: set flags, `CreateFaceTexture()`, `SetFaceBaseMaterial()` (face) or `CreateBodyTexture()`, `SetBodyBaseMaterial()` (body). Vanilla skin-colour handler (`CvsBodyAll.FuncUpdateSkinMainColor`): write `B.skinMainColor`, face colour flags (Base), `CreateFaceTexture`, `SetFaceBaseMaterial`, body colour flags (Base), `CreateBodyTexture`, `SetBodyBaseMaterial`. Partial rebuilds rely on kept input textures: the Maker sets `releaseCustomInputTexture = false` (`CustomScene.cs:103`; default true, ChaInfo.cs:692).

### 6.3 Head change and reload

- `ChangeHead(bool forceChange = false)` (7050) = `StartCoroutine(ChangeHeadAsync(fileFace.headId, forceChange, false))` and `ChangeHead(int _headId, bool forceChange = false)` (7056) = `StartCoroutine(ChangeHeadAsync(_headId, forceChange, false))` (V). `ChangeHeadAsync(int _headId, bool forceChange = false, bool asyncFlags = true)` (7069) returns at once when `_headId == -1` or when `!forceChange && objHead != null && _headId == fileFace.headId` (7071-7073, V). It assigns `fileFace.headId` itself (line 7121, V). Recommended: call `ChangeHead(id, false)` WITHOUT pre-writing `F.headId` (a pre-write makes it a no-op); to rebuild the current head use `ChangeHead(true)`; verify `F.headId == id` afterwards (R: P2).
- Every `yield return` in `ChangeHeadAsync` (lines 7098, 7113, 7227) sits inside an `if (asyncFlags)` block (the `yield break` lines only end the coroutine), so `ChangeHead(...)`, which passes false, completes before `StartCoroutine` returns (V). After any head change re-check shape values (P13): `ChangeHeadAsync` calls `InitShapeFace(...)` (7206) and `ChangeCustomFaceWithoutCustomTexture()` (7207); whether the stored `shapeValueFace` is pushed to the new bones is UNVERIFIED, so call `UpdateShapeFaceValueFromCustomInfo()` and `ChangeSettingEyeTilt()` defensively.
- `Reload(bool noChangeClothes = false, bool noChangeHead = false, bool noChangeHair = false, bool noChangeBody = false)` (6954) = `StartCoroutine(ReloadAsync(..., false))`; with `asyncFlags == false` every `yield` in `ReloadAsync` is guarded (6963-7044), so the call is synchronous (`ChangeHead(true)` is synchronous as well, see above). Effects (V, 6961-7046): body: all body flags + `CreateBodyTexture()`; if `noChangeHead`: all face flags + `CreateFaceTexture()` + `ChangeCustomFaceWithoutCustomTexture()`; else `ChangeHead(true)`; hair, clothes, accessories unless excluded; then ALWAYS `UpdateShapeBodyValueFromCustomInfo()`, `UpdateShapeFaceValueFromCustomInfo()`, `updateBustSize = true`, `reSetupDynamicBoneBust = true`; unless `noChangeBody` `ChangeCustomBodyWithoutCustomTexture()`; `UpdateClothesStateAll()`.
- Bulk "push the whole file edit": `Reload(true, true, true, false)` rebuilds both composite textures, re-applies all `ChangeSetting*` for face and body and re-pushes all shape values without touching head mesh, hair, clothes (R: P12 for time; note SliderUnlocker's `ResetAllSliders` runs after `Reload` and widens sliders). Then re-call `ChangeSettingEyeTilt()`.

### 6.4 Threading and ABMX

- Everything above is Unity API: main thread only. The plugin's dispatcher already serialises commands on the main thread; never call these from the network thread. Coroutines started by `Reload` / `ChangeHead` run inside the same frame while they do not yield.
- KKABMX Harmony-postfixes `ChaControl.SetShapeBodyValue`, `SetShapeFaceValue`, `ChangeAccessoryParent` and `ChangeCustomFaceWithoutCustomTexture` and sets `BoneController.NeedsBaselineUpdate = true` (ABMX source `Shared_KKEC/Core/KKABMX_Core.Hooks.cs`:75-88). Direct array writes plus `UpdateShape*ValueFromCustomInfo()` bypass that hook. Therefore always use the per-index setters; see [ABMX bones](../modules/bones.md).
- `ChaControl.updateShape = true` (setter, ChaInfo.cs:222-227) sets both `updateShapeFace` and `updateShapeBody`; it re-runs the bone copy without re-evaluating the curves, so it is only for flags like `typeBone`.
- Masks that silently override edits are runtime status, not card data: `disableMouthShapeMask`, `disableBustShapeMask[,]`, `nipStandRate`, `skinTuyaRate`, `hohoAkaRate`, `tearsLv`, `hideEyesHighlight`. Read them before judging a screenshot.

## 7. Keeping the Maker UI in sync

### 7.1 Directions (V)

- UI to character is one-way: a slider's `onValueChanged` calls `chaCtrl.SetShapeFaceValue(arrIndex[i], slider.value)` (CvsFaceShapeAll.cs:257) or the equivalent setter / `ChangeSetting*` in each `Cvs*` class. Slider handlers do not check `updateCustomUI`; many toggle handlers do (`!updateCustomUI`).
- Character to UI: `customBase.updateCvsXxx = true`. Each flag is a property over a `BoolReactiveProperty` (`_updateCvsXxx`, CustomBase.cs:81-771 and fields from 1861); its subscriber synchronously raises `actUpdateCvsXxx`, whose subscriber `Cvs*.UpdateCustomUI()` runs `CalculateUI()`, which assigns `slider.value = shapeValue...[arrIndex[i]]` (CvsFaceShapeAll.cs:37-47, 50, subscription 248); then the flag resets.
- `customBase.updateCustomUI = true` (public bool field, CustomBase.cs:1828): `CustomControl.Update` (572-626) sets EVERY `updateCvs*` flag true and then clears `updateCustomUI`. Used after a card load.

### 7.2 The overwrite hazard and the rule (V mechanism, R: P4/P5)

`CalculateUI()` assigns `slider.value`. Unity clamps that to the slider's [min,max] and fires `onValueChanged` when the clamped value differs from the current slider value; the handler then calls `SetShapeFaceValue` with the CLAMPED value. A programmatically written value outside the slider range is therefore silently overwritten in the card data by the next UI refresh. Rule: never leave the range the live slider accepts. With SliderUnlocker that is [-1.0, 2.0] here, except `sldWaistLowW` and hair length, which stay [0,1]; without it [0,1]. If a value beyond that is wanted, widen the slider first or skip UI refresh for that parameter. Refresh is optional: persistence does not need it (section 8); it only keeps panels truthful and prevents a stale panel value from being re-sent when the user touches a slider.

### 7.3 Refresh flag map (panel ownership inferred from index grouping and the event list, UNVERIFIED, P4)

| Group | Registry rows | `customBase` flag |
|---|---|---|
| overall face | `fs` idx 0-5, `head_type`, `face_detail_*` | `updateCvsFaceAll` |
| chin | `fs` idx 6-13 | `updateCvsChin` |
| cheek | `fs` idx 14-18, `cheek_gloss` | `updateCvsCheek` |
| eyebrow | `fs` idx 19-23, `eyebrow_*` | `updateCvsEyebrow` |
| eye shape | `fs` idx 24-37, `eyeline_*` | `updateCvsEye01` |
| eye look | `pupil_*`, `hl_*`, `white_*`, `eyes_in_front` | `updateCvsEye02` |
| nose | `fs` idx 38-40, `nose_id` | `updateCvsNose` |
| mouth | `fs` idx 41-46, `lip_line_*`, `lip_gloss`, `double_tooth` | `updateCvsMouth` |
| ear | `fs` idx 47-51 | `updateCvsEar` |
| mole / makeup | `mole_*` / `mk_*` | `updateCvsMole` / `updateCvsBaseMakeup` |
| all face sliders | every `fs_*` | `updateCvsFaceShapeAll` |
| body overall | `bs` idx 0-3, `skin_*`, `body_detail_*`, `body_outline`, `body_type_bone` | `updateCvsBodyAll` |
| breast | `bs` idx 4-13, `nip_*`, `areola_size`, `bust_*` | `updateCvsBreast` |
| upper / lower body | `bs` idx 14-19 / 20-27 | `updateCvsBodyUpper` / `updateCvsBodyLower` |
| leg / arm | `bs` idx 28-36 / 37-43 | `updateCvsLeg` / `updateCvsArm` |
| other body | `sunburn_*`, `tattoo*`, `underhair_*`, `nail_*` | `updateCvsSunburn`, `updateCvsBodyPaint`, `updateCvsUnderhair`, `updateCvsNail` |
| all body sliders | every `bs_*` | `updateCvsBodyShapeAll` |

Safe superset: `customBase.updateCustomUI = true`. Whether a `Cvs*` panel that has never been opened already has its handlers wired (so that setting its flag does anything) was not established (P4).

## 8. Persistence

### 8.1 What `SaveCharaFile` writes (V, ChaFile.cs:68-145; ChaFileControl.cs:606-635)

| Part | Content | Note |
|---|---|---|
| card PNG, face PNG | optional card image, marker `【KoiKatuChara】`, version string, face image | `Save` needs `pngData` and `facePngData` non-null |
| BlockHeader | MessagePack index of blocks and sizes | |
| Custom | `chaFile.custom` = face + body + hair (all of 1.2 to 1.5) | persisted exactly as in memory, NO range check on save |
| Coordinate | `coordinate[]` incl. each `enableMakeup` / `makeup` | not touched by face/body edits |
| Parameter | name, personality, ... | |
| Status | `chaFile.status` (expression, `nipStandRate`, `skinTuyaRate`, `hohoAkaRate`, mask arrays ...) | saved but NOT loaded: `LoadCharaFile(BinaryReader br, bool noLoadPng = false, bool noLoadStatus = true)` |
| KKEx extended data | ABMX, overlays, other plugins | appended by ExtensibleSaveFormat (02 and 03 docs) |

Maker's Save button path: `chaCtrl.chaFile.SaveCharaFile(path, 255, false)` (CustomCharaFile.cs:292/435/460). Load runs `CheckDataRange(this, true, true, true)` unless `skipRangeCheck` (ChaFileControl.cs:641-672), which is neutralised by SliderUnlocker (2.2).

### 8.2 Runtime-only state (never serialised)

`updateShapeFace/Body`, `updateCM*` flags, `BoneInfo.vct*` arrays and the transforms they feed, all generated textures and material properties (derived from fields on every `Reload`/`ChangeHead`), `hiPoly`, `releaseCustomInputTexture`, `nowCoordinate` (a copy), the Maker UI widgets. ABMX bone modifiers are NOT in `shapeValue*`; they persist only through their own extended-data block.

### 8.3 Why a registry write persists (and the ways it would not)

1. Face and body: writing through `SetShape*Value` or into `F.` / `B.` fields is a write into `chaFile.custom`, which the single Save path serialises. The apply calls only refresh visuals. Never persist by touching shader properties or textures directly.
2. Makeup source of truth: the renderer reads `nowCoordinate.enableMakeup ? nowCoordinate.makeup : fileFace.baseMakeup` (ChaControl.cs:3695, 4390, 4402, 4427, 4443). `enableMakeup` is only (de)serialised in ChaFileCoordinate.cs:53/78 and read at those five sites; vanilla never sets it true, so vanilla edits `baseMakeup`, which is saved in the Custom block (`CvsMakeup.makeup` returns `face.baseMakeup` when `modeMakeup == MakeupMode.Base`, CvsMakeup.cs:38-46, else `chaFile.coordinate[status.coordinateType].makeup`). If a plugin or card turned `nowCoordinate.enableMakeup` on, edits to `baseMakeup` are invisible and the visible makeup lives in the coordinate. A registry must read `chaCtrl.nowCoordinate.enableMakeup` first (P8) and, if true, write both `nowCoordinate.makeup` (live) and `chaFile.coordinate[chaCtrl.fileStatus.coordinateType].makeup` (persisted).
3. UI refresh clamp (7.2) can rewrite an out-of-slider-range shape value in the card.
4. `nowCoordinate` is a copy made by `ChangeCoordinateType` (`chaFile.coordinate[type].SaveBytes()` into `nowCoordinate.LoadBytes`, ChaControl.cs:1814-1815); clothes edits must write both copies (`CvsClothes` `clothes` vs `setClothes`). Face and body have no such split.
5. Verification recipe: after Save, load the file into a scratch `ChaFileControl` and compare `custom.face` / `custom.body` fields with the live ones (overloads at ChaFileControl.cs:641-714).

## 9. Open runtime questions

- P1: log `chaCtrl.hiPoly` in the Maker (creation site not seen). If false, body shape values are remapped to [0.2,0.8] and `_low` texture variants are used.
- P2: after `ChangeHead(id, false)` confirm `F.headId == id`, the head object was replaced, face texture, eyes and shape values are intact (the call itself is synchronous, 6.3).
- P3: toggle `B.typeBone` 0/1, set `updateShape = true`, render head and body, record what changes.
- P4: with a `Cvs*` tab never opened, set its `customBase.updateCvs*` flag and read the slider values; confirm which panel owns which indices by grepping `SetShapeFaceValue(` / `SetShapeBodyValue(` per `Cvs*` file.
- P5: read live `Slider.minValue/maxValue` of one face slider and of `sldWaistLowW`; list the SliderUnlocker plugin `Config.Keys` to get the active range.
- P6: log `fileStatus.disableMouthShapeMask`, `nipStandRate`, `skinTuyaRate`, `hohoAkaRate`, `tearsLv`, `hideEyesHighlight` after Maker start and after expression changes.
- P7: `Config.EtcData` foreground-eyes default for `foregroundEyes/Eyebrow == 0`.
- P8: log `chaCtrl.nowCoordinate.enableMakeup` after loading several cards and switching coordinates.
- P9: calibrate "direction UNVERIFIED" and the pupil/mole/paint slider directions: render each parameter at 0 and 1 against a plain background, record visual direction; confirm the one-frame deferral (screenshot in the same frame vs the next frame).
- P10: with ABMX present, compare `UpdateShapeBodyValueFromCustomInfo()` against per-index `SetShapeBodyValue` for baseline behaviour.
- P11: male path (`ShapeBodyInfoMale`, `mm_base`), other heads' curve assets and magnitudes.
- P12: measure `CreateFaceTexture`, `Reload(true,true,true,false)` and `ChangeHead` times; reset-button default values from `defChaInfo` vs `cf_faceInitValue`.
- P13: after `ChangeHead`, is a non-default `shapeValueFace` visibly re-applied without an explicit `UpdateShapeFaceValueFromCustomInfo()`?
