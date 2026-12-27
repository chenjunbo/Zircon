# AI 放大模型（Real-ESRGAN 紧凑模型）

模型来自 Real-ESRGAN 官方发布（https://github.com/xinntao/Real-ESRGAN ，BSD-3 许可，版权 Xintao Wang）。模型文件不放进仓库，按下面自己生成：

1. 从官方 v0.2.5.0 发布下载 `realesr-general-x4v3.pth`（默认，保留纹理）或 `realesr-animevideov3.pth`（更快、更平滑）。
2. 生成 ONNX（不需要 PyTorch；`pth.py` 只读权重，不执行 .pth 里的任何代码）：

```
python -I toonnx.py realesr-general-x4v3.pth realesr-general-x4v3-fp16.onnx --fp16
```

`--fp16` 是半精度，显卡上快一倍左右。然后用 `Tools/UpscaleArt` 放大，用法见它的 `Program.cs` 开头。
