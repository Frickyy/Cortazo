#!/bin/bash
# Videos de prueba. Uso, con Git Bash: bash crear-videos.sh carpeta
# num-*: el brillo dice que fotograma es (32 + 3 * (n mod 64)). s-*: un destello y un pitido justo en cada segundo. cor-*: ya cortados sin recodificar.
set -e; mkdir -p "$1"; cd "$1"
num() { local o="$1" f="$2"; shift 2; ffmpeg -y -v error -f lavfi -i "color=c=black:s=640x360:r=$f:d=20,format=yuv420p,geq=lum='32+3*mod(N,64)':cb=128:cr=128" -f lavfi -i "sine=frequency=440:sample_rate=48000:duration=20" -c:v libx264 -preset veryfast -crf 12 -c:a aac "$@" "$o"; }
s() { local o="$1" f="$2"; shift 2; ffmpeg -y -v error -f lavfi -i "color=c=black:s=640x360:r=$f:d=12,format=yuv420p,geq=lum='if(eq(mod(N,$f),0)*gt(N,0),235,16)':cb=128:cr=128" -f lavfi -i "aevalsrc='if(gt(t,0.5)*lt(mod(t,1),0.03),0.8*sin(2*PI*1000*mod(t,1)),0)':s=48000:d=12" "$@" "$o"; }
num num-sinb.mp4 60 -bf 0 -g 60 -video_track_timescale 90000   # trae fotogramas "clave" que no son IDR
num num-b.mp4 60 -bf 3 -g 60
num num-b30.mp4 30 -bf 3 -g 60
num num-2997.mp4 30000/1001 -bf 2 -g 48
num num.mkv 60 -bf 3 -g 60
num num.ts 60 -bf 3 -g 60
num num-noedit.mp4 60 -bf 3 -g 60 -use_editlist 0
s s-sinb.mp4 60 -c:v libx264 -preset veryfast -bf 0 -g 60 -c:a aac
s s-b.mp4 60 -c:v libx264 -preset medium -g 60 -c:a aac
s s-b30.mp4 30 -c:v libx264 -preset medium -g 60 -c:a aac
s s-b.mkv 60 -c:v libx264 -preset medium -g 60 -c:a aac
s s-pcm.mov 60 -c:v libx264 -preset medium -g 60 -c:a pcm_s16le
ffmpeg -y -v error -i s-b.mp4 -c copy s-b.ts
ffmpeg -y -v error -ss 3.5 -i num-sinb.mp4 -t 8 -c copy cor-sinb.mp4
ffmpeg -y -v error -ss 3.5 -i num-b.mp4 -t 8 -c copy cor-b.mp4
ffmpeg -y -v error -ss 3.5 -i s-b.mp4 -t 7 -c copy cor-sync.mp4
ls -la
