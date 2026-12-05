using Xunit;

// Several test classes load ONNX models (CUDA on machines with a GPU). Run in parallel they each grab GPU memory at once and
// ONNX Runtime fails with "BFCArena failed to allocate" on 8 GB cards, so the classes of this assembly run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
