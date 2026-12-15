# 待办

- [x] 确认头显是 VIVE Pro 还是 VIVE Pro 2（2026-12-02 记）。2026-12-08 在 B311 的 VR 电脑上确认是 VIVE Pro 2，已写进 docs/design/target_device.md 和开发规范 §7.1。SteamVR 设的是 90 Hz，不改 120 Hz（2026-12-10 定）。每帧预算 2026-12-15 改为保证每秒 30 帧（约 33.3 毫秒）：圣诞版教室在头显里约 18 毫秒，可以接受。

- [x] 跑通打包流程，并给测试场景加数据录制功能（2026-12-02 记）。按某个键开始录制，让测试者把可能用到的手势多录几遍、每种重复几次；录下的数据拿回开发机，直接用来验证手势识别。实际可用的那台机器用 SteamVR。

- [ ] 用示例数据和参考图把 ReGS 的流程跑通（2026-12-02 记）。代码仓库是 https://github.com/HarukiYqM/Reference-based-Scene-Stylization ，已加为子仓库 external/ReGS；示例数据要从作者给的 Google Drive 下载。

- [ ] 3DGS 在头显里闪烁（2026-12-10 记）。2026-12-08 在 B311 的 VR 电脑上看到转头和静止时都有交错的闪烁；12-09 打了左右眼各画一遍的对照包（验证克隆 Builds/SplatViewer-multipass，和 Builds/SplatViewer 一起看），等在头显上对照后定全工程改不改渲染方式。
