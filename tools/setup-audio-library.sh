#!/usr/bin/env bash
# Supported systems: Linux, macOS and Windows (Git Bash) in principle (bash, curl, ffmpeg, ffprobe, python3); no per-file hashes: it builds a content library from live catalogues.
# Muninn: builds the curated, legal audio library (music + effects + ambiences).
#
#   tools/setup-audio-library.sh
#
# Environment overrides:
#   MUNINN_TOOLS  tools folder the app reads (default: the "tools" folder of Muninn's data folder, see tools/paths.sh)
#   LIB_DIR   output library folder   (default: $MUNINN_TOOLS/library)
#   DL_DIR    scratch download folder (default: $MUNINN_TOOLS/dl/lot4-lib;
#                                      deleted at the end unless KEEP_DL=1)
#
# Idempotent: files already present in LIB_DIR are skipped; manifest.json,
# CREDITS.md and LICENSES.txt are always regenerated from the curated list below.
#
# Sources and licences (each verified at run time from the source page/catalogue):
#   - Music:   Kevin MacLeod, incompetech.com, CC BY 4.0 (catalogue pieces.json,
#              stated licence of every piece). Re-encoded to 128 kbps MP3 to save space.
#   - Effects: Kenney (kenney.nl) packs, CC0 (License.txt inside every pack and the
#              pack page says "CC0 License"); Freesound sounds whose own page links
#              to creativecommons.org/publicdomain/zero/1.0/ (CC0). Only the public
#              preview MP3 is used; no API key or login is needed.
# Anything whose licence cannot be confirmed is skipped (and reported).
#
# Requires: bash, curl, ffmpeg, ffprobe, python3.

set -euo pipefail
. "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/paths.sh"

TOOLS_DIR="$(muninn_tools_dir)"
export LIB_DIR="${LIB_DIR:-$TOOLS_DIR/library}"
export DL_DIR="${DL_DIR:-$TOOLS_DIR/dl/lot4-lib}"

for bin in curl ffmpeg ffprobe python3; do
  command -v "$bin" >/dev/null || { echo "missing dependency: $bin" >&2; exit 1; }
done

mkdir -p "$LIB_DIR/music" "$LIB_DIR/effects" "$DL_DIR"

python3 -I - <<'PYEOF'
import json, os, re, subprocess, sys, time, urllib.parse, zipfile, shutil

LIB = os.environ["LIB_DIR"]
DL = os.environ["DL_DIR"]
UA = "Mozilla/5.0"

CATS_ES = {
    "music-calm": "Música tranquila", "music-happy": "Música alegre",
    "music-cinematic": "Música cinematográfica", "music-nostalgic": "Música nostálgica",
    "ui": "Interfaz", "transition": "Transiciones", "crowd": "Gente y público",
    "celebration": "Celebración", "nature": "Naturaleza", "city": "Ciudad",
    "camera": "Cámara", "animals": "Animales",
}

# ---------------------------------------------------------------- curated music
# (id, catalogue title, category, title ES, tags)
MUSIC = [
    ("evening", "Evening", "music-calm", "Atardecer", "calma,tranquilo,guitarra,relax,calm,acoustic,sunset"),
    ("fresh-air", "Fresh Air", "music-calm", "Aire fresco", "piano,calma,paisaje,viaje,calm,piano,travel"),
    ("dream-culture", "Dream Culture", "music-calm", "Cultura de ensueño", "piano,suave,ensueño,calm,dreamy,soft"),
    ("windswept", "Windswept", "music-calm", "Azotado por el viento", "guitarra,cuerdas,paisaje,naturaleza,guitar,strings,landscape"),
    ("summer-day", "Summer Day", "music-calm", "Día de verano", "verano,vacaciones,playa,relax,summer,holiday,beach"),
    ("canon-in-d-two-harps", "Canon in D for Two Harps", "music-calm", "Canon en re para dos arpas", "arpa,clásica,boda,harp,classical,wedding,pachelbel"),
    ("danse-morialta", "Danse Morialta", "music-nostalgic", "Danse Morialta", "piano,recuerdos,nostalgia,memories,piano,reflective"),
    ("past-sadness", "Past Sadness", "music-nostalgic", "Tristeza pasada", "recuerdos,jazz suave,nostalgia,memories,smooth jazz"),
    ("brittle-rille", "Brittle Rille", "music-nostalgic", "Brittle Rille", "caja de música,infancia,recuerdos,music box,childhood,memories"),
    ("gymnopedie-no-2", "Gymnopedie No. 2", "music-nostalgic", "Gymnopédie n.º 2", "piano,satie,clásica,piano,classical,calm"),
    ("gymnopedie-no-3", "Gymnopedie No. 3", "music-nostalgic", "Gymnopédie n.º 3", "piano,satie,clásica,piano,classical,calm"),
    ("reawakening", "Reawakening", "music-cinematic", "Despertar", "piano,violonchelo,emotivo,esperanza,piano,cello,emotional,hope"),
    ("americana", "Americana", "music-cinematic", "Americana", "épico,viaje,carretera,paisaje,epic,road trip,landscape"),
    ("floating-cities", "Floating Cities", "music-cinematic", "Ciudades flotantes", "ambiental,sintetizador,sueño,ambient,synth,dream"),
    ("dreamy-flashback", "Dreamy Flashback", "music-cinematic", "Recuerdo de ensueño", "arpa,campanas,recuerdo,mágico,harp,bells,flashback,magical"),
    ("peaceful-desolation", "Peaceful Desolation", "music-cinematic", "Desolación en paz", "orquesta,paisaje,amanecer,orchestral,landscape,sunrise"),
    ("cipher", "Cipher", "music-cinematic", "Cifra", "electrónica,moderno,ritmo,electronic,modern,driving"),
    ("wallpaper", "Wallpaper", "music-happy", "Fondo de pantalla", "alegre,positivo,ligero,upbeat,positive,light"),
    ("life-of-riley", "Life of Riley", "music-happy", "La vida de Riley", "ukelele,alegre,familia,ukulele,happy,family"),
    ("porch-swing-days-faster", "Porch Swing Days - faster", "music-happy", "Días de porche (rápido)", "folk,verano,familia,folk,summer,family"),
    ("easy-lemon", "Easy Lemon", "music-happy", "Limón fácil", "alegre,ligero,vacaciones,happy,light,holiday"),
    ("inspired", "Inspired", "music-happy", "Inspirado", "positivo,motivador,esperanza,positive,motivational,uplifting"),
    ("bossa-antigua", "Bossa Antigua", "music-happy", "Bossa antigua", "bossa nova,jazz,relajado,verano,bossa nova,jazz,relaxed"),
    ("backbay-lounge", "Backbay Lounge", "music-happy", "Backbay Lounge", "jazz,cafetería,elegante,lounge,jazz,cafe"),
    ("daily-beetle", "Daily Beetle", "music-happy", "Escarabajo diario", "ukelele,juguetón,infantil,ukulele,playful,kids"),
    ("celebration", "Celebration", "music-happy", "Celebración", "fiesta,celebración,cumpleaños,party,celebration,birthday"),
    ("airport-lounge", "Airport Lounge", "music-happy", "Sala de aeropuerto", "viaje,aeropuerto,vacaciones,travel,airport,holiday"),
    ("moonlight-beach", "Moonlight Beach", "music-happy", "Playa a la luz de la luna", "playa,tropical,vacaciones,beach,tropical,steel drum,holiday"),
]

# ---------------------------------------------------------------- curated effects
# source "k": Kenney pack/file ; source "f": Freesound (user, sound id)
# kind: effect|ambience. opts: cap (max seconds), ss (start second), trim (bool)
# (id, kind, category, title, titleEs, tags, src, ref..., opts)
K = "k"; F = "f"
EFFECTS = [
    # --- ui (Kenney, CC0)
    ("ui-click", "effect", "ui", "Soft click", "Clic suave", "clic,botón,click,button", K, "interface-sounds", "click_003.ogg", {}),
    ("ui-select", "effect", "ui", "Select", "Seleccionar", "seleccionar,elegir,select,choose", K, "interface-sounds", "select_002.ogg", {}),
    ("ui-confirm", "effect", "ui", "Confirmation", "Confirmación", "confirmar,aceptar,ok,confirm,accept", K, "interface-sounds", "confirmation_001.ogg", {}),
    ("ui-confirm-soft", "effect", "ui", "Soft confirmation", "Confirmación suave", "confirmar,suave,confirm,soft", K, "interface-sounds", "confirmation_003.ogg", {}),
    ("ui-pluck", "effect", "ui", "Pluck", "Pulsación de cuerda", "pizzicato,notificación,pluck,notification", K, "interface-sounds", "pluck_001.ogg", {}),
    ("ui-glass-tap", "effect", "ui", "Glass tap", "Toque de cristal", "cristal,golpecito,glass,tap", K, "interface-sounds", "glass_003.ogg", {}),
    ("ui-tick", "effect", "ui", "Tick", "Tic", "tic,reloj,tick,clock", K, "interface-sounds", "tick_002.ogg", {}),
    ("ui-toggle", "effect", "ui", "Toggle", "Interruptor", "interruptor,activar,toggle,switch", K, "interface-sounds", "toggle_002.ogg", {}),
    ("ui-open", "effect", "ui", "Open", "Abrir", "abrir,open", K, "interface-sounds", "open_001.ogg", {}),
    ("ui-close", "effect", "ui", "Close", "Cerrar", "cerrar,close", K, "interface-sounds", "close_002.ogg", {}),
    ("ui-back", "effect", "ui", "Back", "Atrás", "atrás,volver,back", K, "interface-sounds", "back_002.ogg", {}),
    ("ui-bong", "effect", "ui", "Soft bong", "Gong suave", "gong,aviso,bong,notification", K, "interface-sounds", "bong_001.ogg", {}),
    ("ui-rollover", "effect", "ui", "Hover", "Pasar por encima", "hover,ratón,rollover,mouse", K, "ui-audio", "rollover2.ogg", {}),
    ("ui-switch", "effect", "ui", "Switch", "Cambio", "cambio,switch", K, "ui-audio", "switch5.ogg", {}),
    # --- transitions
    ("transition-maximize", "effect", "transition", "Rising sweep", "Barrido ascendente", "transición,subida,transition,rise,sweep", K, "interface-sounds", "maximize_005.ogg", {}),
    ("transition-minimize", "effect", "transition", "Falling sweep", "Barrido descendente", "transición,bajada,transition,fall,sweep", K, "interface-sounds", "minimize_005.ogg", {}),
    ("transition-scroll", "effect", "transition", "Soft scroll", "Desplazamiento suave", "transición,desplazar,scroll,slide", K, "interface-sounds", "scroll_003.ogg", {}),
    ("whoosh-short", "effect", "transition", "Short whoosh", "Whoosh corto", "whoosh,transición,rápido,swoosh,transition,fast", F, "DJT4NN3R", 449996, {}),
    ("whoosh-whip", "effect", "transition", "Whip whoosh", "Whoosh de latigazo", "whoosh,zoom,latigazo,whip,zoom", F, "BennettFilmTeacher", 486234, {}),
    ("whoosh-little", "effect", "transition", "Little whoosh", "Whoosh pequeño", "whoosh,suave,transición,soft,transition", F, "ch_ase", 423799, {}),
    ("whoosh-swirl", "effect", "transition", "Swirling whoosh", "Whoosh en remolino", "whoosh,remolino,giro,swirl,spin", F, "Qvantor", 877983, {}),
    ("swoosh-quick", "effect", "transition", "Quick swoosh", "Swoosh rápido", "swoosh,rápido,transición,quick,transition", F, "florianreichelt", 683101, {}),
    ("swoosh-transition", "effect", "transition", "Transition swoosh", "Swoosh de transición", "swoosh,transición,cambio de foto,transition,photo change", F, "adh.dreaming", 632763, {}),
    ("swoosh-flick", "effect", "transition", "Flick swoosh", "Swoosh seco", "swoosh,seco,corto,flick,short", F, "migoreng1", 786514, {}),
    ("magic-transition", "effect", "transition", "Magic transition", "Transición mágica", "mágico,transición,dibujo animado,magic,transition,cartoon", F, "qubodup", 856641, {}),
    ("magic-sparkle-whoosh", "effect", "transition", "Sparkle whoosh", "Whoosh con destellos", "destellos,mágico,brillo,sparkle,magic,shimmer", F, "Qvantor", 877981, {}),
    ("page-turn", "effect", "transition", "Page turn", "Pasar página", "página,libro,álbum,page,book,album", F, "SonicFXAudio", 755981, {}),
    ("page-turn-paper", "effect", "transition", "Paper page turn", "Página de papel", "página,papel,libro,page,paper,book", F, "LilMati", 397551, {}),
    ("slide-projector", "effect", "transition", "Slide projector", "Proyector de diapositivas", "proyector,diapositivas,fotos,slide projector,slides,photos", F, "CHallSmith", 870606, {}),
    # --- camera
    ("shutter-dslr", "effect", "camera", "DSLR camera shutter", "Obturador de réflex", "obturador,cámara,foto,clic,shutter,camera,photo,click", F, "yfjesse", 579884, {}),
    ("shutter-slr", "effect", "camera", "SLR shutter", "Obturador de cámara réflex", "obturador,cámara,foto,shutter,camera,photo", F, "jdaniel1999", 376205, {}),
    ("shutter-click", "effect", "camera", "Camera shutter click", "Clic de obturador", "obturador,clic,cámara,shutter,click,camera", F, "Kodack", 271010, {}),
    ("shutter-phone", "effect", "camera", "Phone camera shutter", "Obturador de móvil", "móvil,cámara,foto,phone,camera,photo", F, "Leonardmedia.nl", 636540, {}),
    ("shutter-film-winder", "effect", "camera", "Film camera with winder", "Cámara de carrete con motor", "carrete,analógica,película,film,analog,winder", F, "Fission9", 693869, {}),
    ("shutter-film-advance", "effect", "camera", "Film shutter and advance", "Obturador y avance de carrete", "carrete,analógica,avance,film,analog,advance", F, "lisaisanut", 734819, {}),
    # --- crowd
    ("applause-crowd", "effect", "crowd", "Crowd applause", "Aplausos del público", "aplausos,público,applause,crowd", F, "AudioSea", 583130, {}),
    ("applause-big", "effect", "crowd", "Big crowd applause", "Gran ovación", "aplausos,ovación,concierto,applause,ovation,concert", F, "kyles", 455660, {"cap": 30}),
    ("applause-small-group", "effect", "crowd", "Small group applauding", "Pequeño grupo aplaudiendo", "aplausos,grupo,applause,group", F, "neilraouf", 484513, {}),
    ("applause-cheering", "effect", "crowd", "Applause with cheering", "Aplausos y vítores", "aplausos,vítores,applause,cheering", F, "Riancodgamer", 414985, {}),
    ("crowd-cheer", "effect", "crowd", "Short crowd cheer", "Vítores de la multitud", "vítores,hurra,multitud,cheer,hooray,crowd", F, "qubodup", 182572, {}),
    ("crowd-cheer-large", "effect", "crowd", "Large crowd cheering", "Gran multitud vitoreando", "vítores,multitud,sorpresa,cheering,crowd,surprise", F, "ShangusBurger", 763828, {}),
    ("audience-laughing", "effect", "crowd", "Audience laughing", "Público riendo", "risas,público,laughter,audience", F, "Alcappuccino", 262983, {}),
    ("kids-laughing", "effect", "crowd", "Kids laughing", "Niños riendo", "niños,risas,infancia,kids,laughter,children", F, "kikorurelas", 642516, {}),
    ("child-laugh", "effect", "crowd", "Child's laugh", "Risa de niño", "niño,risa,child,laugh", F, "medyk3D", 616088, {}),
    ("crowd-murmur", "ambience", "crowd", "Crowd murmur", "Murmullo de gente", "murmullo,gente,multitud,murmur,people,crowd", F, "DigestContent", 444900, {}),
    ("kids-playing-outside", "ambience", "crowd", "Kids playing outside", "Niños jugando fuera", "niños,jugando,parque,kids,playing,park", F, "kyles", 455790, {"cap": 45}),
    # --- celebration
    ("party-horn", "effect", "celebration", "Party horn", "Matasuegras", "fiesta,cumpleaños,matasuegras,party,birthday,horn", F, "audiosmedia", 170583, {}),
    ("party-noisemaker", "effect", "celebration", "Party noisemaker", "Cotillón de fiesta", "fiesta,cotillón,año nuevo,party,noisemaker,new year", F, "beerre", 344965, {"cap": 12}),
    ("champagne-pop", "effect", "celebration", "Champagne cork pop", "Descorchar champán", "champán,brindis,corcho,champagne,toast,cork", F, "Kate_is_yellow", 708201, {}),
    ("cork-pop", "effect", "celebration", "Cork pop", "Corcho", "corcho,botella,cork,bottle", F, "KenRT", 392624, {}),
    ("glass-clink", "effect", "celebration", "Wine glass clink", "Brindis con copas", "brindis,copas,vino,toast,glasses,wine", F, "wasserbjorn", 761136, {}),
    ("cheers", "effect", "celebration", "Cheers", "Chinchín", "brindis,chinchín,cheers,toast", F, "dazza007", 433721, {}),
    ("fireworks-burst", "effect", "celebration", "Fireworks burst", "Explosión de fuegos artificiales", "fuegos artificiales,pirotecnia,fireworks", F, "kingsrow", 349829, {}),
    ("fireworks-display", "effect", "celebration", "Fireworks display", "Espectáculo de fuegos artificiales", "fuegos artificiales,fiesta,año nuevo,fireworks,new year", F, "danlucaz", 569846, {}),
    ("fireworks-long", "effect", "celebration", "Fireworks show", "Fuegos artificiales", "fuegos artificiales,verbena,fireworks", F, "soundmary", 117617, {}),
    ("birthday-kids-singing", "effect", "celebration", "Happy Birthday sung by children", "Cumpleaños feliz cantado por niños", "cumpleaños,canción,niños,birthday,song,children", F, "beautifuldaymonster1968", 770325, {}),
    ("success-chime", "effect", "celebration", "Victory chime", "Campanilla de victoria", "éxito,logro,campanilla,success,achievement,chime", F, "1bob", 717771, {}),
    ("achievement-chimes", "effect", "celebration", "Achievement chimes", "Campanillas de logro", "logro,éxito,campanillas,achievement,success,chimes", F, "LaurenPonder", 635665, {}),
    ("bicycle-bell", "effect", "celebration", "Bicycle bell", "Timbre de bicicleta", "bicicleta,timbre,bicycle,bell", F, "Kinoton", 431320, {}),
    # --- nature (ambiences)
    ("sea-waves-coast", "ambience", "nature", "Sea waves on the coast", "Olas en la costa", "mar,olas,playa,costa,sea,waves,beach,coast", F, "Black_River_Phonogram", 427086, {}),
    ("sea-waves-rocky-beach", "ambience", "nature", "Waves on a rocky beach", "Olas en una playa rocosa", "mar,olas,rocas,sea,waves,rocks", F, "goochiano", 623051, {"cap": 45}),
    ("sea-small-waves", "ambience", "nature", "Small waves", "Olas pequeñas", "mar,olas,orilla,calma,sea,waves,shore,calm", F, "IgorMatijevic", 192553, {}),
    ("sea-surf-seagulls", "ambience", "nature", "Surf and seagulls", "Oleaje y gaviotas", "mar,gaviotas,oleaje,sea,seagulls,surf", F, "moto_harmony", 201284, {"cap": 45}),
    ("rain-window", "ambience", "nature", "Rain on a window", "Lluvia en la ventana", "lluvia,ventana,rain,window", F, "mmorgaine", 333510, {"cap": 45}),
    ("rain-roof", "ambience", "nature", "Rain on a roof", "Lluvia en el tejado", "lluvia,tejado,rain,roof", F, "Duasun", 468025, {}),
    ("rain-neighbourhood", "ambience", "nature", "Rain in the neighbourhood", "Lluvia en el barrio", "lluvia,barrio,rain,neighbourhood", F, "shelbyshark", 513395, {}),
    ("thunder-distant", "ambience", "nature", "Distant thunder", "Trueno lejano", "tormenta,trueno,storm,thunder", F, "bastipictures", 243782, {}),
    ("wind-light", "ambience", "nature", "Light wind outdoors", "Viento suave", "viento,brisa,aire libre,wind,breeze,outdoors", F, "craigsmith", 438886, {}),
    ("wind-strong", "ambience", "nature", "Strong wind", "Viento fuerte", "viento,temporal,wind,gale", F, "Vital_Sounds", 559095, {"cap": 45}),
    ("wind-chimes", "ambience", "nature", "Wind chimes", "Campanillas de viento", "campanillas,viento,wind chimes,breeze", F, "Chelly01", 541113, {}),
    ("forest-birds", "ambience", "nature", "Birds in a forest", "Pájaros en el bosque", "pájaros,bosque,naturaleza,birds,forest,nature", F, "Tumbleweed3288", 381543, {"cap": 45}),
    ("forest-birds-morning", "ambience", "nature", "Forest birds", "Canto de aves del bosque", "pájaros,mañana,bosque,birds,morning,forest", F, "NobodyYouKnowOf", 322355, {"cap": 45}),
    ("river-stream", "ambience", "nature", "River stream", "Arroyo de río", "río,agua,arroyo,montaña,river,water,stream", F, "kyles", 637959, {"cap": 45}),
    ("night-crickets", "ambience", "nature", "Crickets at night", "Grillos por la noche", "grillos,noche,campo,crickets,night,countryside", F, "MrFossy", 521844, {}),
    ("campfire", "ambience", "nature", "Crackling campfire", "Hoguera crepitando", "hoguera,fuego,camping,campfire,fire,crackling", F, "kingsrow", 181563, {}),
    # --- city
    ("street-ambience", "ambience", "city", "Busy street", "Calle concurrida", "calle,ciudad,tráfico,street,city,traffic", F, "florianreichelt", 423450, {}),
    ("station-ambience", "ambience", "city", "Train station ambience", "Ambiente de estación", "estación,tren,viaje,station,train,travel", F, "vdr3", 393702, {}),
    ("busy-station", "ambience", "city", "Busy train station", "Estación con gente", "estación,gente,viaje,station,people,travel", F, "TuneSeeker", 802066, {}),
    ("morning-crowd", "ambience", "city", "Morning crowd", "Gente por la mañana", "gente,mañana,ciudad,crowd,morning,city", F, "iamazerrad", 274363, {}),
    ("cafe-ambience", "ambience", "city", "Cafe ambience", "Ambiente de cafetería", "cafetería,café,gente,cafe,coffee,people", F, "Talitha5", 509950, {}),
    ("bar-ambience", "ambience", "city", "Small bar ambience", "Ambiente de bar", "bar,restaurante,gente,tapas,bar,restaurant,people", F, "Nimlos", 524631, {"cap": 45}),
    ("restaurant-outdoor", "ambience", "city", "Outdoor restaurant", "Restaurante en terraza", "terraza,restaurante,ciudad,terrace,restaurant,city", F, "Garuda1982", 524483, {"cap": 45}),
    ("church-bells", "ambience", "city", "Distant church bells", "Campanas de iglesia a lo lejos", "campanas,iglesia,pueblo,bells,church,village", F, "uniuniversal", 663380, {"cap": 45}),
    ("church-bell", "effect", "city", "Church bell", "Campana de iglesia", "campana,iglesia,church,bell", F, "NachtmahrTV", 556704, {"cap": 20}),
    ("footsteps-stone", "effect", "city", "Footsteps on stone", "Pasos sobre piedra", "pasos,piedra,andar,footsteps,stone,walking", F, "SecureSubset", 813622, {}),
    ("footsteps-wood", "effect", "city", "Footsteps on wood", "Pasos sobre madera", "pasos,madera,andar,footsteps,wood,walking", F, "thomasanthony321", 682774, {}),
    ("footsteps-snow", "effect", "city", "Footsteps in snow", "Pasos en la nieve", "pasos,nieve,invierno,footsteps,snow,winter", F, "Nimlos", 432285, {"cap": 30}),
    ("door-open", "effect", "city", "Door opening", "Puerta que se abre", "puerta,abrir,door,open", K, "rpg-audio", "doorOpen_1.ogg", {}),
    ("door-close", "effect", "city", "Door closing", "Puerta que se cierra", "puerta,cerrar,door,close", K, "rpg-audio", "doorClose_2.ogg", {}),
    ("book-flip", "effect", "city", "Book pages flipping", "Hojas de libro", "libro,páginas,book,pages", K, "rpg-audio", "bookFlip2.ogg", {}),
    ("coins", "effect", "city", "Handling coins", "Monedas", "monedas,dinero,coins,money", K, "rpg-audio", "handleCoins.ogg", {}),
    # --- animals
    ("seagulls", "effect", "animals", "Seagulls", "Gaviotas", "gaviotas,playa,mar,seagulls,beach,sea", F, "kyles", 637813, {}),
    ("seagull-call", "effect", "animals", "Seagull call", "Graznido de gaviota", "gaviota,playa,seagull,beach", F, "steaq", 263786, {}),
    ("dog-bark", "effect", "animals", "Dog bark", "Ladrido de perro", "perro,ladrido,mascota,dog,bark,pet", F, "aunrea", 495658, {}),
    ("rooster", "effect", "animals", "Rooster crowing", "Gallo cantando", "gallo,granja,campo,amanecer,rooster,farm,countryside", F, "BenjaminNelan", 435508, {}),
]

# ---------------------------------------------------------------- helpers
failed = []

def run(cmd, **kw):
    return subprocess.run(cmd, capture_output=True, text=True, **kw)

def curl_text(url, tries=3):
    for i in range(tries):
        r = run(["curl", "-sL", "-m", "60", "-A", UA, url])
        if r.returncode == 0 and r.stdout:
            return r.stdout
        time.sleep(2)
    return ""

def curl_file(url, out, tries=3, extra=()):
    for i in range(tries):
        r = run(["curl", "-sfL", "-m", "180", "-A", UA, *extra, "-o", out, url])
        if r.returncode == 0 and os.path.getsize(out) > 500:
            return True
        time.sleep(2)
    return False

def duration(path):
    r = run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path])
    try:
        return float(r.stdout.strip())
    except ValueError:
        return 0.0

def is_audio(path):
    r = run(["ffprobe", "-v", "error", "-show_entries", "stream=codec_type", "-of", "csv=p=0", path])
    return "audio" in r.stdout

def max_volume(path):
    r = run(["ffmpeg", "-hide_banner", "-nostats", "-i", path, "-af", "volumedetect", "-f", "null", "-"])
    m = re.search(r"max_volume:\s*(-?[\d.]+) dB", r.stderr)
    return float(m.group(1)) if m else None

def slug_to_cap(s):
    return s

def process_effect(src, dst, kind, opts):
    """Trim silence, cap length, normalise loudness, encode MP3 44.1 kHz."""
    cap = float(opts.get("cap", 60 if kind == "effect" else 40))
    ss = float(opts.get("ss", 0))
    tmp = dst + ".tmp.wav"
    pre = ["-ss", str(ss)] if ss else []
    flt = "aresample=44100"
    if kind == "effect" and opts.get("trim", True):
        sr = "silenceremove=start_periods=1:start_threshold=-50dB:detection=peak"
        flt += f",{sr},areverse,{sr},areverse"
    r = run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", *pre, "-i", src,
             "-t", str(cap), "-af", flt, "-c:a", "pcm_s16le", tmp])
    if r.returncode != 0 or not os.path.exists(tmp):
        return False
    d = duration(tmp)
    if d < 0.005:
        os.remove(tmp)
        return False
    fin = 0.02 if kind == "effect" else 0.8
    fout = 0.05 if kind == "effect" else 1.2
    fout = min(fout, d / 3)
    fin = min(fin, d / 3)
    fades = f"afade=t=in:st=0:d={fin:.3f},afade=t=out:st={max(d - fout, 0):.3f}:d={fout:.3f}"
    if d < 3:
        mv = max_volume(tmp)
        gain = 0.0 if mv is None else max(min(-3.0 - mv, 24.0), -24.0)
        norm = f"volume={gain:.2f}dB"
    else:
        target = -20 if kind == "effect" else -26
        norm = f"loudnorm=I={target}:TP=-2:LRA=11"
    r = run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", tmp,
             "-af", f"{norm},{fades}", "-ar", "44100", "-c:a", "libmp3lame", "-q:a", "4", dst])
    os.remove(tmp)
    return r.returncode == 0 and os.path.exists(dst)

manifest_items = []
def add(item):
    manifest_items.append(item)

# ---------------------------------------------------------------- music
print("== Music (Kevin MacLeod, CC BY 4.0)")
pieces_path = os.path.join(DL, "pieces.json")
if not os.path.exists(pieces_path) or os.path.getsize(pieces_path) < 1000:
    curl_file("https://incompetech.com/music/royalty-free/pieces.json", pieces_path)
try:
    pieces = {p["title"]: p for p in json.load(open(pieces_path))}
except Exception as e:
    pieces = {}
    print("  cannot read the incompetech catalogue:", e)
faq = curl_text("https://incompetech.com/llms.txt")
by4 = "creativecommons.org/licenses/by/4.0" in faq
if not by4:
    print("  WARNING: could not confirm CC BY 4.0 from the incompetech catalogue notice; skipping all music")
for mid, title, cat, title_es, tags in MUSIC:
    if not by4:
        failed.append(f"music/{mid}: licence not confirmed")
        continue
    p = pieces.get(title)
    if not p:
        failed.append(f"music/{mid}: not in catalogue")
        continue
    rel = f"music/{mid}.mp3"
    dst = os.path.join(LIB, rel)
    if not os.path.exists(dst):
        raw = os.path.join(DL, "m-" + mid + ".mp3")
        url = "https://incompetech.com/music/royalty-free/mp3-royaltyfree/" + urllib.parse.quote(p["filename"])
        if not (curl_file(url, raw) and is_audio(raw)):
            failed.append(f"music/{mid}: download failed ({url})")
            continue
        r = run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", raw, "-vn", "-map_metadata", "-1",
                 "-ar", "44100", "-c:a", "libmp3lame", "-b:a", "128k", dst])
        os.remove(raw)
        if r.returncode != 0 or not os.path.exists(dst):
            failed.append(f"music/{mid}: encode failed")
            continue
        print("  +", rel)
    else:
        print("  =", rel, "(present)")
    add({
        "id": mid, "kind": "music", "title": title.replace(" - faster", " (faster)"), "titleEs": title_es,
        "category": cat, "categoryEs": CATS_ES[cat],
        "tags": [t.strip() for t in tags.split(",")] + ["Kevin MacLeod"],
        "file": rel, "duration": round(duration(dst), 2), "license": "CC-BY-4.0",
        "author": "Kevin MacLeod",
        "source": "https://incompetech.com/music/royalty-free/index.html?isrc=" + p.get("isrc", ""),
        "credit": f"\"{title}\" by Kevin MacLeod (incompetech.com), licensed under CC BY 4.0",
    })

# ---------------------------------------------------------------- Kenney packs
print("== Kenney packs (CC0)")
kenney_ok = {}
def kenney_pack(pack):
    if pack in kenney_ok:
        return kenney_ok[pack]
    d = os.path.join(DL, "kenney-" + pack)
    page = curl_text("https://kenney.nl/assets/" + pack)
    if "CC0 License" not in page:
        kenney_ok[pack] = None
        return None
    if not os.path.isdir(os.path.join(d, "Audio")):
        os.makedirs(d, exist_ok=True)
        pid = ("assets/" + pack).encode().hex()
        j = run(["curl", "-sL", "-m", "60", "-A", UA, "-H", "Referer: https://kenney.nl/assets/" + pack,
                 "-H", "X-Requested-With: XMLHttpRequest", "https://kenney.nl/download-link/" + pid]).stdout
        try:
            url = json.loads(j)["url"]
        except Exception:
            kenney_ok[pack] = None
            return None
        z = d + ".zip"
        if not curl_file(url, z):
            kenney_ok[pack] = None
            return None
        with zipfile.ZipFile(z) as zf:
            zf.extractall(d)
        lic = open(os.path.join(d, "License.txt"), errors="replace").read() if os.path.exists(os.path.join(d, "License.txt")) else ""
        if "Creative Commons Zero" not in lic and "CC0" not in lic:
            shutil.rmtree(d)
            kenney_ok[pack] = None
            return None
    kenney_ok[pack] = d
    return d

# ---------------------------------------------------------------- Freesound
fs_cache = {}
def freesound(user, sid):
    """Return (title, preview mp3 url) only if the sound page states CC0."""
    key = (user, sid)
    if key in fs_cache:
        return fs_cache[key]
    page_url = f"https://freesound.org/people/{urllib.parse.quote(user)}/sounds/{sid}/"
    h = curl_text(page_url)
    res = None
    if h and "publicdomain/zero/1.0" in h and "Creative Commons 0" in h:
        m = re.search(r'data-mp3="([^"]+)"', h)
        t = re.search(r'og:title" content="([^"]*)"', h)
        if m:
            res = (t.group(1) if t else "", m.group(1).replace("-lq.mp3", "-hq.mp3"))
    fs_cache[key] = res
    time.sleep(0.5)
    return res

print("== Effects and ambiences (CC0)")
for (eid, kind, cat, title, title_es, tags, src, a, b, opts) in EFFECTS:
    rel = f"effects/{eid}.mp3"
    dst = os.path.join(LIB, rel)
    if src == "k":
        author = "Kenney (kenney.nl)"
        source = "https://kenney.nl/assets/" + a
    else:
        author = a
        source = f"https://freesound.org/people/{urllib.parse.quote(a)}/sounds/{b}/"
    if not os.path.exists(dst):
        raw = None
        if src == "k":
            d = kenney_pack(a)
            if not d:
                failed.append(f"effects/{eid}: Kenney pack {a} unavailable or licence not confirmed")
                continue
            raw = os.path.join(d, "Audio", b)
            if not os.path.exists(raw):
                failed.append(f"effects/{eid}: {b} not in pack {a}")
                continue
        else:
            info = freesound(a, b)
            if not info:
                failed.append(f"effects/{eid}: Freesound {b} licence not confirmed as CC0 (or page unreachable)")
                continue
            raw = os.path.join(DL, f"fs-{b}.mp3")
            if not (curl_file(info[1], raw) and is_audio(raw)):
                failed.append(f"effects/{eid}: preview download failed")
                continue
        ok = process_effect(raw, dst, kind, opts)
        if src == "f" and os.path.exists(raw):
            os.remove(raw)
        if not ok:
            failed.append(f"effects/{eid}: processing failed")
            continue
        print("  +", rel)
    else:
        print("  =", rel, "(present)")
    add({
        "id": eid, "kind": kind, "title": title, "titleEs": title_es,
        "category": cat, "categoryEs": CATS_ES[cat],
        "tags": [t.strip() for t in tags.split(",")],
        "file": rel, "duration": round(duration(dst), 2), "license": "CC0",
        "author": author, "source": source, "credit": "",
    })

# ---------------------------------------------------------------- manifest + docs
with open(os.path.join(LIB, "manifest.json"), "w", encoding="utf-8") as f:
    json.dump({"version": 1, "items": manifest_items}, f, ensure_ascii=False, indent=2)
    f.write("\n")

lines = ["# Muninn audio library: credits", "",
         "Generated by tools/setup-audio-library.sh. Every item below has its licence verified at the source.", ""]
by4_items = [i for i in manifest_items if i["license"] == "CC-BY-4.0"]
cc0_items = [i for i in manifest_items if i["license"] == "CC0"]
lines += ["## CC BY 4.0 (attribution required)", "",
          "Music by Kevin MacLeod (incompetech.com), licensed under Creative Commons: By Attribution 4.0 License",
          "(http://creativecommons.org/licenses/by/4.0/). Files were re-encoded to 128 kbps MP3. "
          "When you publish a film that uses one of these tracks, print the credit line:", ""]
for i in sorted(by4_items, key=lambda x: x["title"]):
    lines.append(f"- {i['credit']} ({i['source']})")
lines += ["", "## CC0 (no attribution required)", "",
          "Dedicated to the public domain (http://creativecommons.org/publicdomain/zero/1.0/). "
          "Authors are listed as a courtesy; Freesound sounds are the public preview versions.", ""]
for i in sorted(cc0_items, key=lambda x: (x["category"], x["title"])):
    lines.append(f"- {i['title']} - {i['author']} - {i['source']}")
with open(os.path.join(LIB, "CREDITS.md"), "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")

with open(os.path.join(LIB, "LICENSES.txt"), "w", encoding="utf-8") as f:
    f.write("""Licences used in the Muninn audio library
==========================================

CC-BY-4.0  Creative Commons Attribution 4.0 International
           https://creativecommons.org/licenses/by/4.0/
           Legal code: https://creativecommons.org/licenses/by/4.0/legalcode
           Used for: music/ (Kevin MacLeod, incompetech.com). Credit is required
           when you distribute a film that uses the track; see "credit" in
           manifest.json and CREDITS.md.

CC0        Creative Commons Zero 1.0 Universal (public domain dedication)
           https://creativecommons.org/publicdomain/zero/1.0/
           Used for: effects/ (Kenney packs and Freesound sounds marked CC0).
           No attribution required.

PD         Public domain (not used in this build).
""")

print()
print(f"items: {len(manifest_items)}  (music {sum(i['kind']=='music' for i in manifest_items)}, "
      f"effect {sum(i['kind']=='effect' for i in manifest_items)}, "
      f"ambience {sum(i['kind']=='ambience' for i in manifest_items)})")
if failed:
    print("FAILED / SKIPPED:")
    for x in failed:
        print("  -", x)
PYEOF

if [ "${KEEP_DL:-0}" != "1" ]; then
  rm -rf "$DL_DIR"
fi
du -sh "$LIB_DIR"
