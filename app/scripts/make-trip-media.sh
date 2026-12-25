#!/usr/bin/env bash
set -e
# Builds a 16-photo trip (Gijón, Oviedo, León, Madrid, Valencia, Barcelona) with GPS and dates written in EXIF from ~/projects/photostory-media/photos, to review the travel map.
# Usage: bash app/scripts/make-trip-media.sh [folder]   (needs exiv2)
dest=${1:-${MUNINN_TOOLS:-$HOME/projects/photostory-tools}/work/trip}
mkdir -p $dest; rm -f $dest/*.jpg
places=("43.5322 -5.6611 2026:08:10" "43.5322 -5.6611 2026:08:10" "43.5410 -5.6700 2026:08:10" "43.3603 -5.8448 2026:08:11" "43.3603 -5.8448 2026:08:11" "42.5987 -5.5671 2026:08:12" "42.5987 -5.5671 2026:08:12" "40.4168 -3.7038 2026:08:13" "40.4168 -3.7038 2026:08:13" "40.4530 -3.6883 2026:08:14" "39.4699 -0.3763 2026:08:15" "39.4699 -0.3763 2026:08:15" "41.3874 2.1686 2026:08:17" "41.3874 2.1686 2026:08:17" "41.4036 2.1744 2026:08:18" "41.3851 2.1734 2026:08:18")
i=0
ls ${E2E_LIBRARY:-$HOME/projects/photostory-media}/photos/*.jpg | grep -v -i "group\|family\|market\|street" | head -16 | while read f; do
  p=${places[$i]}; lat=$(echo $p|cut -d' ' -f1); lon=$(echo $p|cut -d' ' -f2); d=$(echo $p|cut -d' ' -f3)
  out=$dest/$(printf "trip_%02d.jpg" $i); cp "$f" $out
  latref=N; lonref=E; alat=$lat; alon=$lon
  case $lat in -*) latref=S; alat=${lat#-};; esac
  case $lon in -*) lonref=W; alon=${lon#-};; esac
  conv() { python3 -c "import sys;v=float(sys.argv[1]);d=int(v);m=int((v-d)*60);s=round(((v-d)*60-m)*60*100);print(f'{d}/1 {m}/1 {s}/100')" $1; }
  exiv2 -q -M"set Exif.GPSInfo.GPSLatitudeRef $latref" -M"set Exif.GPSInfo.GPSLatitude $(conv $alat)" -M"set Exif.GPSInfo.GPSLongitudeRef $lonref" -M"set Exif.GPSInfo.GPSLongitude $(conv $alon)" -M"set Exif.Photo.DateTimeOriginal $d 1$((i%9)):00:00" -M"set Exif.Image.DateTime $d 1$((i%9)):00:00" $out 2>&1 | head -2
  i=$((i+1))
done
ls $dest | wc -l
exiv2 -pa $dest/trip_07.jpg 2>/dev/null | grep -i "GPS\|DateTimeOr"
