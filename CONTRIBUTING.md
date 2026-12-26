## コードへの貢献方法

### Snap.Hutao.Remastered プロジェクト

1. [Visual Studio 2026 Community](https://visualstudio.microsoft.com/downloads/) をダウンロードしてインストールします。
   - ワークロードを手動で選択する必要はありません。Visual Studio が自動で処理します。
   - ワークロードのインストールをスムーズに進めるため、Visual Studio Installer は閉じておいてください。
2. 本リポジトリをフォークし、ローカル環境へクローンします（安定したネットワーク環境をご利用ください）。または以下の手順でもクローンできます。<img width="400" alt="image" src="https://github.com/user-attachments/assets/6d861b6b-d3b7-48d0-8241-257c9b7ead54" />

3. `Snap.Hutao.Remastered\src\Snap.Hutao.Remastered\Snap.Hutao.Remastered.slnx` を Visual Studio で開きます。必要なワークロードのインストールが促され、自動的に再起動されます。

### プルリクエストの作成

- コントリビューターのブランチからのコード変更は、すべて `dev` ブランチへのマージのみ許可されています。
- コミットが `main` ブランチへマージされた際に関連 Issue が自動的にクローズされるよう、[キーワード](https://docs.github.com/ja/get-started/writing-on-github/working-with-advanced-formatting/using-keywords-in-issues-and-pull-requests) を用いて PR やコミットと Issue を紐付けてください。

### バイナリパッケージのテスト

自身の GitHub リポジトリへプッシュすると GitHub Actions が自動的に実行され、生成された `.msi` ビルドファイルを確認・インストールできます（MSBuild による Release ビルドです）。また、ビルド構成を Release に変更して `Snap.Hutao.Remastered.Installer` をローカルでビルドすることも可能です。

## 新しい Issue の作成

ユーザーが問題を迅速に解決でき、開発者も効率よく対応できるよう、Snap.Hutao.Remastered ではよくある問題を解説するドキュメントと、不具合報告用の Issue テンプレートを用意しています。

新しい Issue を立てる前に、以下のページをご確認ください：

- [よくある質問（FAQ）](https://snaphutaorp.org/zh/advanced/FAQ)
- [よくあるプログラム例外](https://snaphutaorp.org/zh/advanced/exceptions)
- [現在オープン中のバグ報告 Issue 一覧](https://github.com/SnapHutaoRemasteringProject/Snap.Hutao.Remastered/issues?q=is%3Aissue+is%3Aopen+label%3ABUG)

新しい Issue を作成する際は、Issue テンプレートを使用してください：

- 開発者が問題を再現できるよう、事象を詳細に記載してください。
- 再現手順はステップバイステップで記述してください。
- プログラムのクラッシュに関する Issue の場合：
  - 必ず Device ID を記載してください。
  - Windows イベントビューアーを確認し、関連する `.NET Error` の詳細を本文に添付してください。

## ドキュメントの修正

Snap.Hutao.Remastered のドキュメントサイトは [SnapHutaoRemasteringProject/Snap.Hutao.Remastered.Docs](https://github.com/SnapHutaoRemasteringProject/Snap.Hutao.Remastered.Docs) リポジトリで管理されています。以下の手順でローカル環境にてプレビューできます：

1. [NodeJS 24](https://nodejs.org/en/download/) をダウンロードしてインストールします。
2. ドキュメントリポジトリをクローンします。
3. ドキュメントプロジェクトのルートディレクトリで `npm install` を実行します。
4. `npm run docs:dev` を実行し、ポート `5173` でプレビューを開始します。

### ローカライズ（多言語対応）

Snap.Hutao.Remastered.Docs は多言語サイトとして設計されており、各言語は `docs` ディレクトリ配下に独立したフォルダを持ちます。

**新しい言語のドキュメントを追加したい場合は、[ドキュメントリポジトリで Issue を作成](https://github.com/SnapHutaoRemasteringProject/Snap.Hutao.Remastered.Docs/issues/new/choose) して開発者に環境構築を依頼するか、ご自身で以下の手順を進めてください：**

1. `zh` フォルダをコピーし、新しい言語コードにリネームします。
2. 新しい言語フォルダ内で翻訳作業を進めます。
3. `docs/.vuepress/sidebar` フォルダ内の `zh.ts` を複製します：
   1. `{language_code}.ts` にリネームします。
   2. 4 行目の `/zh/` を `/{language_code}/` に変更します。
   3. すべての `text` フィールドを翻訳します。
4. `docs/.vuepress/navbar` フォルダ内の `zh.ts` を複製します：
   1. `{language_code}.ts` にリネームします。
   2. すべての `/zh/` を `/{language_code}/` に置換します。
   3. すべての `text` フィールドを翻訳します。
5. `docs/.vuepress/config.ts` の `locales` および `plugins/docsearchPlugin/locales` に言語情報を追加します。
6. `docs/.vuepress/theme.ts` の `locales` に言語情報を追加します。
