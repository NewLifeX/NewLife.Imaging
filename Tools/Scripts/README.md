# 构建与文档脚本

本目录集中存放仓库级脚本，根目录只保留项目入口文件。

| 脚本 | 用途 | 常用命令 |
|------|------|----------|
| `sync-readme-languages.ps1` | 按 `readme-languages.json` 生成各 README 的语言切换行 | `pwsh -File Tools/Scripts/sync-readme-languages.ps1 -Check` |
| `sync-readme-package.ps1` | 从 `README.md` 生成 `README.nuget.md`，并校验 `PackageReadmeFile` | `pwsh -File Tools/Scripts/sync-readme-package.ps1 -Check` |
| `check-readmes.ps1` | 校验各 README 的标题数、代码围栏、链接数、locales 徽章、翻译说明与英文标题残留 | `pwsh -File Tools/Scripts/check-readmes.ps1` |

## README 校验

```powershell
# 生成语言切换行与 NuGet 包版 README
pwsh -File Tools/Scripts/sync-readme-languages.ps1
pwsh -File Tools/Scripts/sync-readme-package.ps1

# 只校验不写入（CI 使用）
pwsh -File Tools/Scripts/sync-readme-languages.ps1 -Check
pwsh -File Tools/Scripts/sync-readme-package.ps1 -Check

# 多语言结构完整性
pwsh -File Tools/Scripts/check-readmes.ps1
```

新语种先登记 `readme-languages.json`，再补对应 `README.xx.md`，最后由脚本生成切换行；`README.nuget.md` 由脚本生成，不手工修改。
