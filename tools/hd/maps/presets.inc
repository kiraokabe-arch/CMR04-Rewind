; How each kind of surface is rebuilt. A country map defines the pools (which DR2 textures are
; road, ground and rock in its location) and includes this file, then common.inc.
; A surface keeps the layout and colours of the original; its texel noise is dropped and the DR2
; material closest in colour shows through at its own scale.
preset road      blend pool:road   repeat=1 crossover=0.5 reach=6 clean=1 strength=1.0 relief=0.6
preset ground    blend pool:ground repeat=1 crossover=0.8 reach=10 clean=1 strength=1.1 relief=0.6
; rock faces and banks have their own cracks and ledges drawn in: those stay, the surface between
; them takes the grain of a DR2 mineral material (a rock pool holds stone, gravel or bare earth)
preset rock      blend pool:rock   repeat=2 crossover=0.5 reach=3 strength=0.7 relief=0.4
; walls have their own stones drawn in: only the grain of the stone is added
preset wall      blend pool:rock   repeat=2 crossover=0.5 reach=1.5 strength=0.6 relief=0.3
