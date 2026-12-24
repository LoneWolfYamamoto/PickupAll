# Pickup All (PickupAll) 1.2.2

Walk near gathering points, items on the ground, glowing monster drops, tracks and insect spots, and they are picked up automatically. Items that do not fit in your pouch are left where they are.

## What it does

- When your hunter comes near, the mod picks up gathering points and items on the ground, glowing monster drops (including Wyvern Tears), tracks, and insect spots such as Flashfly and Thunderbug spots.
- Items go into your pouch as after a hand pickup. No pickup animation is played. Gathering points with several gathers, such as mining outcrops and bone piles, are emptied at once (only the common kinds of gathering points).
- Before each gather it checks your pouch. An item at its carry limit, a gather that would not fit completely, and a new item when the pouch has no free slot are left at the point. A new item for the item pouch is taken only when at least 1 slot will still be free after taking it, because auto-crafting can add a second item. So normally no gather is wasted, and the mod's own pickups normally do not open the game's "replace an item" window.
- It works only for your own hunter, and only in quests and expeditions. It does nothing in Astera, Seliana, your room or the training area.

## Requirements

- Monster Hunter: World: Iceborne (PC / Steam), game version 15.23 (build 421810).
- SharpPluginLoader 2.0.0 (https://github.com/Fexty12573/SharpPluginLoader) and the .NET 8 runtime. With another version of SharpPluginLoader some features may switch themselves off.

## Installation

1. Install SharpPluginLoader 2.0.0 first.
2. Extract the zip into the game folder (the folder that contains `MonsterHunterWorld.exe`), so that `nativePC\plugins\CSharp\PickupAll\PickupAll.dll` exists.
3. The config file `nativePC\plugins\CSharp\PickupAll\PickupAll.json` is created on the first start. Edit it while the game is closed.

## Usage

It works as soon as it is installed; no keys are needed. To turn it off, set `Enabled` to `false`.

- `F5` opens the settings menu: change the on/off switch, the kinds to pick up (`PickDrops` and the others), the range for each kind and the height difference, and making room when a pouch is full (one box for `AutoPouchReset` and `AutoSendMaterials`, needs PouchResetKey) during play, with immediate effect.

## Settings

Distances are in metres, times in seconds.

| Setting | Default | Description |
|---|---|---|
| `Name` | `"PickupAll"` | Config name used by SharpPluginLoader. Do not change. |
| `Version` | `"3"` | Format number of the config file, not the mod version. Do not change. |
| `Enabled` | `true` | `false` turns the mod off. |
| `ReadOnly` | `false` | `true` picks up nothing; it only counts the points near you and writes them to the log (with `WriteLog` on). |
| `PickDrops` | `true` | Pick up glowing monster drops. |
| `PickTracks` | `true` | Pick up tracks. |
| `PickGathering` | `true` | Pick up gathering points and items on the ground. |
| `PickInsects` | `true` | Pick up insect spots (and a glowing crab on some special quest maps). |
| `DropRangeMeters` | `15` | Range for glowing drops (0.5 to 50). |
| `TrackRangeMeters` | `15` | Range for tracks (0.5 to 50). |
| `GatherRangeMeters` | `4` | Range for gathering points and items on the ground (0.5 to 50). |
| `InsectRangeMeters` | `4` | Range for insect spots (0.5 to 50). |
| `MaxHeightMeters` | `5` | Largest height difference between your hunter and a point (0.5 to 50). |
| `TakeAllGathers` | `true` | Take every gather left of a gathering point at once. `false` takes one gather per pickup. |
| `SkipItemIds` | `[]` | Item numbers (the game's internal item ids) that are never picked up. Empty: nothing is skipped. |
| `RespectPickupTiming` | `false` | `true` picks up only when your current action would let the game offer a pickup (not in the middle of an attack); the automatic pouch reset and the sending of materials wait in the same way. With `false` it also picks up during attacks. |
| `MinSecondsBetweenPickups` | `0.02` | Shortest time between two pickups (0.02 to 10). |
| `MaxPicksPerPoint` | `5` | A point that is still there after this many pickups in a row, and after more pickups than it had gathers, is left alone for the rest of the stage (1 to 100). |
| `AutoPouchReset` | `true` | With PouchResetKey installed: when the item pouch is full, put the pouch back to its starting contents, as PouchResetKey's key does. See "Works well with". Without PouchResetKey this does nothing. |
| `AutoPouchResetSeconds` | `10` | Shortest time between two automatic resets (3 to 600). |
| `AutoPouchResetMaxPerStage` | `30` | Largest number of automatic resets per stage (1 to 1000). |
| `AutoPouchResetAfterPickSeconds` | `0.3` | No automatic reset and no request to send materials within this time after one of this mod's own pickups (seconds, 0.1 to 5). After a pickup by hand the wait is 2 s. |
| `AutoPouchResetChat` | `true` | Let PouchResetKey show its chat message after an automatic reset. `false` resets quietly. |
| `AutoSendMaterials` | `true` | With PouchResetKey 1.1.0 or later installed: when a pickup is refused because the material pouch has no free slot or the material is at its carry limit, ask PouchResetKey to send the materials to the item box (PouchResetKey decides what may go; see its `SendMaterials` and `MaterialKeepIds`). In multiplayer and in the arenas only with PouchResetKey 1.2.0 or later. Without PouchResetKey this does nothing. `false` stops only these requests: PouchResetKey still sends on its own when the material pouch is nearly full (its `SendMaterialsAtFreeSlots`). |
| `AutoSendMaterialsSeconds` | `3` | Shortest time between two requests to send materials (3 to 600). |
| `AutoSendMaterialsMaxPerStage` | `120` | Largest number of requests to send materials per stage (1 to 1000). |
| `AutoSendMaterialsChat` | `true` | Let PouchResetKey show its chat line after materials were sent. `false` sends quietly. |
| `WriteLog` | `false` | `true` writes every pickup, and every point that was left and why, to the mod's own log file in `nativePC\plugins\CSharp\PickupAll\logs`. A new file is made at every game start; old files are not deleted. With `false` no log file or folder is created. |
| `DumpKey` | `"End"` | Only with `WriteLog` on: writes the pickup points within `DumpRangeMeters` to the log (while the game window is in front and Ctrl is not held). `""` means no key. Key names: `End`, `Home`, `Insert`, `Delete`, `PageUp`, `PageDown`, `Pause`, `F1`-`F12`, `NumPad0`-`NumPad9`, `A`-`Z`, `0`-`9`. |
| `RangeMeters` | `15` | Log only: points within this distance are counted in the summary lines (1 to 100). |
| `DumpRangeMeters` | `30` | Log only: range of the `DumpKey` list (1 to 200). |
| `EntriesPerFrame` | `32` | How many entries of the game's list of objects with a button prompt are read per frame (8 to 512). A higher number finds points sooner but costs more time per frame; gathering points, drops and insect spots within reach are checked every frame anyway. |
| `SummarySeconds` | `10` | Log only: shortest time between two summary lines (1 to 600). |
| `HeartbeatSeconds` | `120` | Log only: a summary line at least this often (10 to 3600). |
| `SettleSeconds` | `3` | Time to wait after a stage change, or after your hunter is created again, before picking up (0.5 to 30). |
| `FieldStages` | `[101, 102, 103, 104, 105, 106, 107, 108, 109, 201, 202, 203, 403, 405, 409, 412, 413, 415, 416, 417]` | Stages where the mod works: `101` to `109` (the five regions, the Great Ravine, Hoarfrost Reach, the Guiding Lands), `201` to `203` (the arenas and a siege area), and `403`, `405`, `409`, `412`, `413`, `415`, `416`, `417` (special quest maps). |

## Settings menu (F5)

- Press `F5` in the game to open the settings menu. It is built into this mod, so there is nothing else to download.
- The menu lists all SharpPluginLoader mods you have installed. Most mods by LoneWolfYamamoto can be switched on and off and set up there while you play.
- With several of these mods installed, there is still only one menu.
- The menu starts in English and can be switched to Japanese. The language also applies to the settings screens of the mods. Its key (`MenuKey`), its language and the values you change are kept in `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json`. Mods with a settings screen of their own keep their settings in their own json file.
- A value you changed in the menu is used again at the next start, even if you edit the mod's config file. To change it, use the menu again, or delete `ModMenuSettings.json` while the game is closed.

## Multiplayer

- It works in multiplayer with the same settings and at the same speed as in solo play. Other players do not see your hunter pick anything up. It changes nothing of other players.
- Objects that are gone for the whole team once one hunter takes them are left to the team while other hunters are there.
- It picks things up faster and from farther away than by hand, which is an advantage.
- After the quest goal is reached or the quest fails, it goes on until the countdown is over, alone and online. If you stay in the same area after the quest, it starts again about 3 seconds after the area has loaded.

## Known issues

- Some things are never picked up: slinger ammo, carving, animals and objects with another button prompt (such as toads), points that never run out, and points that give no item. Pick them up by hand.
- Pickups made by this mod are not counted in the quest's gathering tally.

## Works well with

- **SlingerAutoLoad** (loads slinger ammo automatically): this mod leaves slinger ammo to SlingerAutoLoad, so with both installed, slinger ammo is picked up automatically as well as gathered items and drops.
- **ShinyDropsGalore** (makes monsters drop many glowing drops at once): walk up to the pile and this mod picks it all up. With PouchResetKey as well, materials that reach their carry limit go to the item box, so picking up goes on.
- **PouchResetKey** (one key puts the pouch back to what it held when you set out): with both installed, they work together with the default settings. When a pickup is refused because the pouch is full, PouchResetKey is asked to make room, and the item is then picked up.
  - When the item pouch is full, the pouch is put back to its starting contents, but only if that makes room. By default, at most once every 10 s and 30 times per stage (`AutoPouchResetSeconds`, `AutoPouchResetMaxPerStage`). Never in the arenas.
  - When a material cannot be picked up because the material pouch has no free slot or that material is at its carry limit, all the materials in the material pouch that may go are sent to the item box (PouchResetKey 1.1.0 or later). The game does this itself at the end of a quest or expedition; this only does it earlier. By default, at most once every 3 s and 120 times per stage (`AutoSendMaterialsSeconds`, `AutoSendMaterialsMaxPerStage`). Apart from this, PouchResetKey also sends them by itself, without being asked, when the material pouch has 6 free slots or fewer (its `SendMaterialsAtFreeSlots`). Those limits and `AutoSendMaterials` do not apply to that; it stops when PouchResetKey's `SendMaterialsAtFreeSlots` is `0`. PouchResetKey sends on its own in multiplayer only from its version 1.2.1, and never in the arenas. In multiplayer and in the arenas, the requests from this mod work only with PouchResetKey 1.2.0 or later, and in the arenas not in quests with fixed equipment such as arena quests and challenge quests. If you abandon the quest afterwards, the materials sent during that quest are lost.
  - With PouchResetKey's default settings, a reset sends items that were not in the pouch when you set out, and counts above the starting count, to the item box, and used-up items are taken back from the box. The game saves these changes to your pouch and item box. Back up your save data.
  - While PouchResetKey's `Ammo` is `true` (its default), the ammo pouch is reset too, so ammo and coatings you crafted or picked up in the field beyond the start count go to the item box. Bow and bowgun users who want to avoid this: set PouchResetKey's `Ammo` or this mod's `AutoPouchReset` to `false`.

## Compatibility

- With another mod that also picks up glowing drops automatically (an AutoLoot-type mod), set `PickDrops` to `false` here or turn off automatic drop pickup in the other mod.

## Uninstallation

Close the game and delete the folder `nativePC\plugins\CSharp\PickupAll`. When you have removed all mods by LoneWolfYamamoto, you can delete the folder `ModMenuSettings` too.

## Disclaimer

- This is an unofficial mod. It is not affiliated with Capcom or Nexus Mods. Monster Hunter is a trademark of Capcom Co., Ltd.
- The mod reads and writes values in the game's memory while the game runs. Back up your save data and use it at your own risk.
- The software is provided "as is", without warranty of any kind (see `LICENSE`). The author is not responsible for any damage resulting from its use.

## Credits

- SharpPluginLoader by Fexty (MIT License): https://github.com/Fexty12573/SharpPluginLoader
- HunterPie (https://github.com/HunterPie/HunterPie): the list of stage numbers.

## Building from source

1. Install the .NET 8 SDK.
2. Copy `SharpPluginLoader.Core.dll` from `<game>\nativePC\plugins\CSharp\Loader\` into a folder named `ref` next to `PickupAll.csproj` (or pass the folder with `-p:SplRefDir=<folder>/`).
3. Run `dotnet build -c Release`. The plugin is written to `bin\Release\net8.0\PickupAll.dll`.

## License

MIT License, Copyright (c) 2026 LoneWolfYamamoto. See `LICENSE` (`LICENSE.txt` in the zip).

Source: https://github.com/LoneWolfYamamoto/PickupAll

## 日本語

**採取ポイントや落とし物を自動で拾う**

近づくだけで、採取ポイント、地面のアイテム、モンスターの光る落とし物、痕跡、虫の採取ポイントを自動で拾います。ポーチに入らない物は取らずに残します。

### 概要

- ハンターが近づくだけで、採取ポイントと地面のアイテム、モンスターの光る落とし物（竜の涙を含む）、痕跡、光蟲や雷光虫などの虫の採取ポイントを自動で拾います。
- アイテムは手で拾ったときと同じようにポーチに入ります。拾うモーションは出ません。採掘ポイントや骨塚のように何回か採れる採取ポイントは、残りをまとめて取ります（よくある種類だけ）。
- 取る前にポーチを確かめ、所持数の上限にあるアイテム、1 回の採取で出る数が入りきらないアイテム、空き枠がないときの新しいアイテムは取らずに残します。自動調合で 2 種類目のアイテムが増えることがあるため、アイテムポーチの新しいアイテムは、取ったあとも空き枠が 1 つ以上残るときだけ取ります。そのため採取回数は通常無駄にならず、この MOD が拾うときにアイテムの入れ替え画面が開くことも通常ありません。
- 動くのは自分のハンターだけで、クエスト中と探索中だけです。アステラ、セリエナ、マイハウス、トレーニングエリアでは動きません。

### 使い方

導入するだけで動きます。キー操作は要りません。止めたいときは、設定の `Enabled` を `false` にします。

- `F5` の設定メニュー：ゲームの途中で、オン/オフ、拾う種類（`PickDrops` など）、種類ごとの拾う距離と高さの差、ポーチがいっぱいのときに空けるか（`AutoPouchReset` と `AutoSendMaterials` を 1 つのチェックで。PouchResetKey が必要）を変えられ、すぐ効きます。

### 主な設定

- `PickDrops`・`PickTracks`・`PickGathering`・`PickInsects`（初期値はすべて `true`）：光る落とし物、痕跡、採取ポイントと地面のアイテム、虫の採取ポイントを拾うかどうかを切り替えます。
- `GatherRangeMeters`・`InsectRangeMeters`（初期値 `4`）、`DropRangeMeters`・`TrackRangeMeters`（初期値 `15`）：採取ポイントと地面のアイテム、虫の採取ポイント、光る落とし物、痕跡を拾う距離（m）です。上下の高さの差の上限は `MaxHeightMeters`（初期値 `5`）です。
- `TakeAllGathers`（初期値 `true`）：何回か採れる採取ポイントの残りを一度に取ります。`false` にすると 1 回分ずつ取ります。
- `SkipItemIds`（初期値 `[]`）：拾わないアイテムを、ゲーム内のアイテム番号で指定します。
- `AutoPouchReset`、`AutoSendMaterials`（初期値はどちらも `true`）：PouchResetKey と一緒に使うとき、アイテムポーチがいっぱいならポーチを出発時の中身に戻し、素材ポーチに空き枠がないときや素材が所持数の上限のときは素材をアイテムボックスへ送ります。`false` でそれぞれ止めます（PouchResetKey が自分で素材を送るのは止まりません）。
- `MinSecondsBetweenPickups`（初期値 `0.02`）：次の物を拾うまでの最短の間（秒）です。0.02〜10 で決めます。落とし物の山も、近づけばすぐに拾い切ります。
- `RespectPickupTiming`（初期値 `false`）：`true` にすると、ゲームが拾う操作を受け付けるアクションのときだけ拾い、攻撃の途中は拾いません。自動で戻すときと素材を送るときも、同じように待ちます。

全設定は上の英語の Settings の表にあります。

### マルチプレイ

- マルチプレイでもソロと同じ設定、同じ速さで拾います。1 人が取ると全員の分がなくなる物は、ほかのハンターがいる間は仲間に残します。ほかのプレイヤーの画面でも、自分のハンターは拾う動作をしません。ほかのプレイヤーの物は何も変えません。
- 手で拾うより速く、遠くから拾えるので有利になります。
- クエストの目標を達成したあとや失敗したあとも、カウントダウンが終わるまで拾います。ソロでもオンラインでも同じです。クエストのあと同じ場所の探索に残ったときは、読み込みが終わって約 3 秒で、また拾い始めます。

### 注意点

- 拾わない物：スリンガーの弾、剥ぎ取り、カエルなど別のボタンで扱う生き物や仕掛け、なくならない採取ポイントなどです。これらは手で拾ってください。
- この MOD で拾った物は、クエストの採取数の集計には数えられません。

### おすすめの組み合わせ

- SlingerAutoLoad（スリンガー弾を自動で装填する MOD）：この MOD はスリンガー弾を拾わず SlingerAutoLoad に任せるので、一緒に使うと採取物や落とし物に加えて、スリンガー弾も自動で拾えます。
- ShinyDropsGalore（モンスターの光る落とし物を一度にたくさん落とす MOD）：落ちた光る落とし物の山を、近づくだけでまとめて拾います。PouchResetKey も入れると、素材が所持数の上限になったときにアイテムボックスへ送るので、そのまま拾い続けます。
- PouchResetKey（キー 1 つでポーチを出発時の中身に戻す MOD）：一緒に入れると初期設定のまま連携します。ポーチがいっぱいで拾えないとき、PouchResetKey に頼んで空きを作り、空いたところで拾います。
  - アイテムポーチがいっぱいのときは、戻せば空きができる場合だけ、ポーチを出発時の中身に戻します。初期設定では、10 秒に 1 回まで、1 つのマップで 30 回までです（`AutoPouchResetSeconds`、`AutoPouchResetMaxPerStage`）。闘技場では戻しません。
  - 素材ポーチに空き枠がないときや、拾う素材が所持数の上限のときは、素材ポーチの送れる素材をまとめてアイテムボックスへ送ります（PouchResetKey 1.1.0 以降）。クエストや探索の終わりにゲームがすることを、先にするだけです。初期設定では、3 秒に 1 回まで、1 つのマップで 120 回までです（`AutoSendMaterialsSeconds`、`AutoSendMaterialsMaxPerStage`）。これとは別に、PouchResetKey は、頼まれなくても、素材ポーチの空き枠が 6 つ以下になると素材を送ります。こちらには、この MOD の回数の上限も `AutoSendMaterials` も効かず、PouchResetKey の `SendMaterialsAtFreeSlots` を `0` にすると止まります。PouchResetKey が自分で送るのは、マルチプレイでは PouchResetKey 1.2.1 以降だけで、闘技場では動きません。この MOD が頼む分は、マルチプレイと闘技場では PouchResetKey 1.2.0 以降のときだけ送ります。闘技場の、装備の決まったクエスト（闘技大会、チャレンジクエストなど）では送りません。送ったあとにクエストをリタイアすると、そのクエストで送った素材はなくなります。
  - PouchResetKey の初期設定では、戻すと、出発時のポーチになかったアイテムと出発時より多い分はアイテムボックスへ送られ、使った分はボックスから補われます。この変更はセーブデータに保存されます。
  - PouchResetKey の `Ammo` が `true`（初期値）のときは弾ポーチも戻り、現地で調合したり拾ったりした弾やビンのうち、出発時より多い分はアイテムボックスへ送られます。弓・ボウガンでこれを避けたいときは、PouchResetKey の `Ammo` か、この MOD の `AutoPouchReset` を `false` にしてください。

### 他の MOD との併用

- 光る落とし物を自動で拾うほかの MOD（AutoLoot のような MOD）と一緒に使うときは、この MOD の `PickDrops` を `false` にするか、もう片方の MOD で落とし物の自動回収をオフにしてください。

### クレジット

- SharpPluginLoader（Fexty、MIT License）：https://github.com/Fexty12573/SharpPluginLoader
- HunterPie（https://github.com/HunterPie/HunterPie）：ステージ番号の一覧を参考にしました。

### 必要なもの

- Monster Hunter: World: Iceborne（PC / Steam）ver. 15.23（build 421810）
- SharpPluginLoader 2.0.0（https://github.com/Fexty12573/SharpPluginLoader）と .NET 8 ランタイム。ほかの版では一部の機能が止まることがあります。

### 導入

- SharpPluginLoader 2.0.0 を先に導入します。
- zip をゲームフォルダ（`MonsterHunterWorld.exe` のある場所）に展開し、`nativePC\plugins\CSharp\PickupAll\PickupAll.dll` の位置に置かれるようにします。
- 設定ファイル `nativePC\plugins\CSharp\PickupAll\PickupAll.json` は初回起動時に作られます。編集はゲームを閉じてから行ってください。

### 設定メニュー（F5）

- ゲーム中に `F5` を押すと、設定メニューが開きます。この MOD に入っているので、ほかに導入するものはありません。
- メニューには、導入している SharpPluginLoader の MOD がすべて並びます。LoneWolfYamamoto の MOD は、ほとんどがゲーム中にオン/オフと設定を変えられます。
- この作者の MOD を複数入れていても、メニューは 1 つだけです。
- 初めは英語で、画面の上で日本語に切り替えられます。各 MOD の設定画面も同じ言語になります。メニューのキー（`MenuKey`）、言語、変えた値は `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json` に残ります。自分の設定画面を持つ MOD の設定は、その MOD の json に残ります。
- メニューで変えた値は、MOD の設定ファイルを書き換えても、次の起動でまた使われます。変えるときはメニューで変え直すか、ゲームを閉じて `ModMenuSettings.json` を削除してください。

### 削除

- ゲームを閉じて `nativePC\plugins\CSharp\PickupAll` フォルダを削除します。
- この作者の MOD をすべて削除したら、`ModMenuSettings` フォルダも削除できます。

### 注意

- 非公式の MOD です。Capcom および Nexus Mods とは関係ありません。Monster Hunter は株式会社カプコンの商標です。
- ゲームの実行中にメモリ上の値を読み書きします。セーブデータのバックアップを取り、自己責任でお使いください。
- 無保証です。使用によって生じた損害について、作者は責任を負いません。

### ライセンス

- MIT License（Copyright (c) 2026 LoneWolfYamamoto）。ソース：https://github.com/LoneWolfYamamoto/PickupAll
