# Vulkan pipeline seeds

`<main build id>.tsv` lists the pipeline states (shader keys and fixed-function state, no game data and no paths) of one game build.
When it exists for the installed build, the launcher passes it as `NXRT_VK_PIPELINE_SEED` and the runtime makes those pipelines on two
background threads while the game boots, instead of at their first draw. On a fresh install this removed about 600 on-the-spot
pipeline creations in a 3-minute co-op session (1.6 s of creation, up to 11 ms each) on an RTX laptop.

`d6efcc0a51c1c792e1a83d986077ce97.tsv` is the seed for game update 1.0.5 (the supported build), recorded from a full co-op session.
Seeds for other builds, and your own sessions' records (`pipelines.tsv` beside the pipeline cache), stay local: copy a record here and
name it with the first 32 hex digits of the main module's build ID, followed by `.tsv`. A listed pipeline whose shaders the cache lacks
is skipped.

[Shader prewarm guide](../../../docs/SHADER_PREWARM.md)
