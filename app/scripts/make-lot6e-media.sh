#!/usr/bin/env bash
# Media for app/scripts/review-lot6e.mjs: a few photos, a synthetic 360 picture (with the GPano tag) and a video with faces.
set -euo pipefail
work="${MUNINN_TOOLS:-$HOME/projects/photostory-tools}/work/lot6e"
media="$HOME/projects/photostory-media"
mkdir -p "$work/media"
i=0
for f in "Smiling_woman_pink_shirt.jpg" "Sunset_at_Bang_Tao_beach_-_01.jpg" "Family_picnic_Buena_Vista_Lagoon-557488.jpg" "Bennett_Lake.jpg" "Group_Photo_Khunjerab.jpg" "Pizza_12.jpg"; do
  ln -sf "$media/photos/$f" "$work/media/photo$i.jpg"
  i=$((i + 1))
done
ln -sf "$work/pano360.jpg" "$work/media/pano360.jpg"
# A video with faces: a slow pan and zoom over a group photo (the faces move across the frame).
if [ ! -f "$work/media/group-pan.mp4" ]; then
  ffmpeg -v error -y -loop 1 -i "$media/photos/Group_Photo_Khunjerab.jpg" -t 8 -r 25 -vf "crop=3024:1701:0:900,scale=3200:1800,zoompan=z='1.0+0.0006*on':x='(iw-iw/zoom)*on/200':y='(ih-ih/zoom)/2':d=1:s=1920x1080:fps=25" -pix_fmt yuv420p -c:v libx264 -crf 20 "$work/media/group-pan.mp4"
fi
ls -la "$work/media"
