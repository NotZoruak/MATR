# Pull Request

提交前请阅读 [贡献指南](https://github.com/NotZoruak/MATR/blob/develop/docs/CONTRIBUTING.md)。

## 关联 Issue

<!-- Closes #123 / Fixes #123 / Related #123；没有 Issue 时请说明需求来源。 -->

## 变更摘要

<!-- 用 2～5 条 bullet 说明改了什么。PR 标题会直接作为版本公告中的一条变更，必须使用面向用户的中文摘要。 -->

## 公告处理

<!--
默认情况下，一个合并 PR 在下次 Release 公告中生成一条变更。
如果改动不应出现在公告中，请添加 skip-changelog 标签；没有该标签时不要在标题中写内部实现细节。
发布 PR（将 `develop` 合入 `main`）属于集成动作，必须添加 `skip-changelog` 标签。
若同一个功能需要拆分为多个 PR，请让每个 PR 都能独立描述一个用户可感知的结果。
-->

- [ ] PR 标题可以直接作为面向用户的公告条目
- [ ] 已选择正确的公告标签；不需要公告时已添加 `skip-changelog`

## 验证

<!-- 请写清楚执行了什么验证、结果如何。不要只写“已测试”。涉及构建时请贴出实际执行的命令与结果。 -->

- [ ] 我已阅读并遵守[贡献指南](https://github.com/NotZoruak/MATR/blob/develop/docs/CONTRIBUTING.md)
- [ ] 我已对照贡献指南中的[提交前自查清单](https://github.com/NotZoruak/MATR/blob/develop/docs/CONTRIBUTING.md#提交前自查清单)逐项确认
- [ ] 涉及平台相关改动时，已说明 Windows 与 macOS 的验证情况

## 截图 / 日志 / 说明

<!-- 涉及界面、资源识别、工作流失败或 Bug 修复时，请提供截图、日志、Actions 链接或复现步骤。 -->
