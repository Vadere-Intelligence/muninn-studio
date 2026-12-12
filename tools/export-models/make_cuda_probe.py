"""Writes the tiny graph the engine runs to check that CUDA works (src/Muninn.Analysis/Runtime/cuda-probe.onnx, embedded in the assembly).
  export-env/.venv/bin/python make_cuda_probe.py ../../src/Muninn.Analysis/Runtime/cuda-probe.onnx
A 3x3 convolution (loads cuDNN) and a matrix product (loads cuBLAS) on an 8x8 picture: input `x` float32 [1,1,8,8], output `y` float32 [1,4].
It needs no downloaded model, so the probe answers the same whatever packs are installed.
"""
import sys
import numpy as np
import onnx
from onnx import helper, TensorProto, numpy_helper

w = numpy_helper.from_array(np.full((1, 1, 3, 3), 1.0 / 9.0, dtype=np.float32), "w")
shape = numpy_helper.from_array(np.array([1, 64], dtype=np.int64), "shape")
m = numpy_helper.from_array(np.full((64, 4), 0.01, dtype=np.float32), "m")
nodes = [
    helper.make_node("Conv", ["x", "w"], ["c"], pads=[1, 1, 1, 1]),
    helper.make_node("Relu", ["c"], ["r"]),
    helper.make_node("Reshape", ["r", "shape"], ["f"]),
    helper.make_node("MatMul", ["f", "m"], ["y"]),
]
graph = helper.make_graph(nodes, "cuda-probe",
                          [helper.make_tensor_value_info("x", TensorProto.FLOAT, [1, 1, 8, 8])],
                          [helper.make_tensor_value_info("y", TensorProto.FLOAT, [1, 4])],
                          [w, shape, m])
model = helper.make_model(graph, opset_imports=[helper.make_opsetid("", 13)], producer_name="muninn")
model.ir_version = 8
onnx.checker.check_model(model)
onnx.save(model, sys.argv[1])
