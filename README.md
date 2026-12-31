# SignBench

セーブURLの署名と圧縮にかかる時間を、Udon上で測定するVRChatワールド。

公開ワールド: <https://vrchat.com/home/world/wrld_85e00559-f773-4183-b884-017950e310ac/>

## 測定方法

1. `Assets/Scenes/VRCDefaultWorldScene`を開いて再生する(ClientSim)。クライアントで測定する場合は、ビルドしてワールドに入室する。
2. 正面のキューブをInteractする。結果は上のパネルと、ログの`[SignBench]`の行に出力される。

   | キューブ | 処理 |
   | --- | --- |
   | 1 | base64url + HMAC-SHA256 |
   | 2 | deflate + base64url + HMAC-SHA256 |
   | 3 | base64url + SipHash-2-4 |
   | 4 | deflate + base64url + SipHash-2-4 |
   | 5 | bitmap + base64url + HMAC-SHA256 |
   | 6 | bitmap + base64url + SipHash-2-4 |
   | 7 | bitmap + base64url + SipHash-2-4(raw) |

   bitmapはJSONの`l_achieve`のIDリストを、IDごとに1ビットのビットマップ(base64urlの文字列)に置き換える。ビット位置は`Assets/SignBench/save.json`の`l_achieve`の並び順で決まる。

   rawはbase64urlの文字列ではなく、base64urlにする前のJSONのバイト列を署名の入力にする。

3. 条件は右のパネルで変更する。

   | 項目 | 内容 |
   | --- | --- |
   | n | 平均を取るための実行回数 |
   | deflate chain | deflateが一致検索で調べる候補の数。大きいほど圧縮後のサイズが小さくなり、処理時間は長くなる |
   | HMAC fast | HMAC-SHA256の実装を`HmacSha256Fast.cs`に切り替える。出力は変わらない |
   | 入力欄 | セーブURL。`data=`の値をbase64urlからデコードしたJSONを処理する。空の場合は`Assets/SignBench/save.json`を使用する |

## 出力の照合

ログの出力を、Pythonで計算した期待値と照合する。

```
python Tools/verify_signbench.py <ログファイル> --json <入力データのファイル>
```

入力データのファイルには、`Assets/SignBench/save.json`か、入力欄に入力したセーブURLを保存したファイルを指定する。セーブURLで測定した場合は、ビット位置を決めるJSONを`--table Assets/SignBench/save.json`で渡す。

ログファイルは、クライアントの場合は`output_log_*.txt`、ClientSimの場合はUnityの`Editor.log`である。

## 変更する場合

- 鍵は`SignBench.cs`の`KEY`で定義している。
- 左のパネルに表示されるソースは、`Assets/SignBench/Source`にある複製である。`.cs`を変更した場合はシーンを組み立て直す。
- シーン上のSignBench以下は`Tools/SceneSetup.cs`が生成している。組み立て直す手順は次のとおり。SignBenchの子オブジェクトは作り直されるため、手動で加えた変更は残らない。
  1. Unityを閉じる。
  2. `Tools/SceneSetup.cs`を`Assets/Editor`にコピーする。
  3. `Unity.exe -batchmode -projectPath <プロジェクト> -executeMethod SceneSetup.Build -logFile <ログ>`を実行する。
  4. `Assets/Editor/SceneSetup.cs`を削除する。
