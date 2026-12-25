# Golden receipt images

Binary PBM files, one per fixture in `../Inputs`, named `<fixture>.pbm`. They do not exist until the first run with
`KILIAN_UPDATE_GOLDEN=1`, which writes the current render of every fixture into this folder. Convert them to PNG, review them, then commit.
