using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CodeBrix.Audio.Engine.Tests")]

// CodeBrix.Audio's public reverb, FFT and Decent Sampler convolution are fronts over the one shared
// implementation in CodeBrix.Audio.Engine.Acoustics / CodeBrix.Audio.Engine.Dsp, which stays internal.
[assembly: InternalsVisibleTo("CodeBrix.Audio")]
