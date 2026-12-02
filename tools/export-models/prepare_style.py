"""Make an ONNX model-zoo fast_neural_style model usable at any picture size.

The published files (BSD-3-Clause, onnx/models vision/style_transfer/fast_neural_style) declare a fixed 1x3x224x224 input and list the weights as graph
inputs, so ONNX Runtime refuses other sizes and cannot fold the constants. This script frees the height and width and drops the weights from the inputs.

    prepare_style.py <source.onnx> <destination.onnx>
"""
import sys

import numpy as np
import onnx
import onnxruntime as ort

ort.set_default_logger_severity(4)
source, destination = sys.argv[1], sys.argv[2]
model = onnx.load(source)
graph = model.graph
weights = {i.name for i in graph.initializer}
for item in list(graph.input):
    if item.name in weights:
        graph.input.remove(item)
for tensor in list(graph.input) + list(graph.output):
    dims = tensor.type.tensor_type.shape.dim
    for index, name in ((2, "height"), (3, "width")):
        dims[index].ClearField("dim_value")
        dims[index].dim_param = name
del graph.value_info[:]
onnx.save(model, destination)

session = ort.InferenceSession(destination, providers=["CPUExecutionProvider"])
probe = (np.random.rand(1, 3, 320, 480) * 255).astype("float32")
result = session.run(None, {session.get_inputs()[0].name: probe})[0]
assert result.shape == probe.shape, result.shape
print("ok", destination, result.shape)
