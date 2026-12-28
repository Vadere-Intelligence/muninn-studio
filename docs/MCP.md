# Muninn for AI agents (MCP)

`muninn-server --mcp` is a local server that lets an AI agent (Claude Code, Codex or any other client of the
[Model Context Protocol](https://modelcontextprotocol.io)) work with Muninn as you do: look at the folders you allow and at your
library, import photos, make and edit films, export them, design covers and photobooks, and make and burn a Blu-ray or DVD with menus.

It runs on your computer and talks to the agent over standard input and output. It opens no network port. Muninn's own AI models
are not needed; without them the film is made from dates and technical data, and the answer says so.

**It can burn discs and delete things, and it asks you each time, if your client can show you the question.** With a client that cannot,
it refuses all that; it still makes disc images and saves over files of the output folder with a yes that the agent brings from the
chat, and nobody can prove that you gave it. A client may also be set to answer the questions by itself: look at its settings.
It also asks before it replaces a file, changes anything outside
the output folder or downloads something. Turning the computer off, sending your pictures to the agent, telling it the names of
places, maps from the internet and taking objects out of videos are off until you switch them on. [Permission](#permission) has the
whole list, with what it never does.

[Set it up](#set-it-up-from-source) · [What each thing needs](#what-each-thing-needs) · [Settings](#settings) · [Permission](#permission) · [Privacy](#privacy) ·
[How it works](#how-it-works) · [What it can do](#what-it-can-do) · [Limits](#limits) · [Adding an area](#adding-an-area)

**The installers do not start this server yet**: for now it runs from the source code.

## Set it up from source

Follow [Install and build](DEVELOPMENT.md#install-and-build) first (`npm ci` and `npm run build`), and then `npm run app:build`,
which also makes `app/dist-electron/agent-rules.cjs`: the editing rules of the app, that this server runs.

The server is `src/Muninn.Server/bin/Release/net10.0/muninn-server`. Nothing is allowed until you say so in its arguments.

**Claude Code**

```bash
claude mcp add muninn --env DISPLAY="$DISPLAY" -- \
  /path/to/muninn-studio/src/Muninn.Server/bin/Release/net10.0/muninn-server --mcp \
  --allow ~/Pictures/Asturias --allow ~/Music --output ~/Videos/Muninn
```

**Codex** (`~/.codex/config.toml`)

```toml
[mcp_servers.muninn]
command = "/path/to/muninn-studio/src/Muninn.Server/bin/Release/net10.0/muninn-server"
args = ["--mcp", "--allow", "/home/me/Pictures/Asturias", "--allow", "/home/me/Music", "--output", "/home/me/Videos/Muninn"]
env = { DISPLAY = ":0" }
```

`DISPLAY` matters on Linux: the renderer needs a screen, and many clients give their servers an almost empty environment. On a
computer without a screen, start a virtual one that stays (`Xvfb :99 &`) and give `DISPLAY=:99`. Do not wrap the server in
`xvfb-run`: that screen goes away with the client, and the jobs with it. The variables of the
[developer guide](DEVELOPMENT.md#tools-models-and-caches-where-the-app-looks) (`MUNINN_TOOLS`, `MUNINN_FONT`...) go in the same place.

Then ask for something like: *"Make a Blu-ray with the photos in Asturias and Picos and these two songs, about ten minutes, called
Summer 2026."*

## What each thing needs

From the source code you install it yourself. `muninn_check` says what is missing before anything is made, and
`app.info` all that Muninn finds on the computer. The **tools folder** is `~/.local/share/muninn/tools` on Linux (the others are in
[EXTRAS.md](EXTRAS.md)), or what `MUNINN_TOOLS` says.

| For | It takes |
|---|---|
| Any film | `ffmpeg` with `ffprobe`, and a screen (`DISPLAY`, see above) |
| Blu-ray and Ultra HD | [OpenBDAuth](https://github.com/ZClassified/OpenBDAuth/releases) **1.40.1** in `<tools>/OpenBDAuth`; a Python with Pillow for it (`python3 -m venv <tools>/obda-venv-lite && <tools>/obda-venv-lite/bin/pip install pillow`); [tsMuxeR](https://github.com/teaching-droid/tsMuxer/releases) **4.0.0**, the program in `<tools>/tsMuxer/bin/`. In other places: `MUNINN_OBDA`, `MUNINN_OBDA_PYTHON` and `MUNINN_TSMUXER_DIR` |
| AVCHD | tsMuxeR alone |
| DVD | `dvdauthor` and `genisoimage` |
| Checking a finished Blu-ray | On Linux, `udisksctl` (package `udisks2`) |
| Checking a finished DVD | `python3` and `libdvdnav` (package `libdvdnav4` in Debian and Ubuntu). It cannot be had on Windows |
| Voices that read and subtitles from what is heard | By hand, with `tools/setup-audio.sh`: [EXTRAS.md](EXTRAS.md). `extras.download` does not have them |
| Names of towns, for titles, chapters and the map | The extra `photos`, and GeoNames by hand: [EXTRAS.md](EXTRAS.md). A GPX route gives the photos a place without them |
| What uses an AI model | Its extra, with `extras.download` |

**Without any model** you can make, edit and export films, with maps from a GPX, texts, layers, colour, music and covers, and make
discs. The film is put together from dates and technical data: it does not know which photos are good, nor the beat of the music.
What needs a model: faces, searching by words, colourising, art styles, removing or picking objects, photos in 3D, slow motion with new
frames, enlarging, separating a voice from the music.

## Settings

The arguments of the server are the only settings, and only you write them: no tool can change them, and an argument that is not
understood stops the server.

| Argument | What it does | Without it |
|---|---|---|
| `--allow FOLDER` | The agent may read photos, videos, songs and films from this folder. It can be repeated | Nothing can be read except the output folder |
| `--output FOLDER` | The one folder films, discs and the rest are written to. What is in it can be read | Nothing can be written |
| `--previews` | **Pictures are sent to the agent, and so to the provider of its model**: of your films, menus, covers and books, of the people of a video, and sheets with the photos of your library that it asks for | Each answer has the path of a file for you to open |
| `--place-names` | The names of the places Muninn worked out from the photos are told to the agent, may be seen in the pictures it gets, and it can search the library by them | They are left out, and so are the pictures that show one, also with `--previews` |
| `--online-maps` | Maps can be drawn with the detailed streets of OpenStreetMap, which learns which areas are looked at | A film that has the detailed map switched on is drawn without the internet, and the answer says so. The film does not change |
| `--video-erase` | Objects can be taken out of videos. The licence of the extra it needs does not allow commercial use | It is refused |
| `--power` | The agent may ask to turn off or suspend the computer when its jobs end | It cannot, not even by asking |
| `--confirm-in-chat` | With a client that cannot show you a question, the agent asks you in the chat and its word that you said yes is enough for everything that asks | What cannot be undone or reaches outside the output folder is refused with such a client |
| `--cache FOLDER` | Another cache, where the jobs and the open films are kept | The cache of the app |

Folders are full paths, or start with `~/`. `MUNINN_LANG` (`en` or `es`) sets the language of the answers; otherwise it is that of
the system.

## Permission

Every action says what it does, and what it needs follows from that. It is checked in one place before anything is done, and the agent
cannot change it.

**It does without asking** what leaves your things as they were or can be put back:

- Looking: at the allowed folders, at your films and at the part of the library that is inside those folders.
- Making new files in the output folder: films, videos, covers, photobooks. A file that exists is not written over.
- Editing a film. Each edit is a step that can be undone, and your `.muninn` file does not change until it is saved.
- Stars, tags, albums and names of people of the library (never joining two people), and the language of the answers.
- Stopping a job of its own that is not a burn.

**It asks you each time**, and only your yes goes on:

- **Burning a disc, and stopping a burn.** Both can ruin a disc.
- **Deleting**: albums, watched folders, extras. The same goes for joining two people, hiding one and dismissing a proposed film, which have no
  way back. The photos and videos themselves are never deleted.
- Replacing a file, such as saving a film over its own file (`film.save`) or the design of its cover beside it (`covers.save`).
- Making the image of a disc, which takes hours.
- Changing something of yours outside the output folder: importing from a camera, a card or a scanner, watching or reading folders for the
  library, and correcting the clock of a camera or a phone, which changes the dates of its photos in all the library.
- Adding to the transitions and effects you have made, replacing one or deleting it: they are for all your films.
- Downloading from the internet, and sending anything of yours to another computer.

**Off until you add its argument** ([Settings](#settings)): pictures for the agent, the names of places, the detailed map of the
internet, taking objects out of videos, and turning off or suspending the computer, which asks you each time as well.

**It never**:

- reads or writes outside the folders of its arguments and those of Muninn itself (its library, its cache, its extras). An import or a scan
  reads the device you say yes to, and copies into one of the allowed folders;
- deletes or changes your photos, videos and songs;
- tells the coordinates of a photo, with any argument;
- changes its own arguments, or takes a yes for one thing as a yes for another.

How you are asked depends on the client:

1. If the client can show you a question (*elicitation*), it does, and only your yes goes on.
2. If it cannot, only two things can go on: making the image of a disc, and saving over a file of the output folder. The first call makes
   nothing: it answers with a summary for you and a code. The same call with that code does it. The code works once, for 30 minutes, and
   only for exactly the same films, files, output and options.
3. The rest is refused: burning, deleting, joining people, replacing a file that is not in the output folder, downloading, importing,
   correcting clocks, changing your effects and turning the computer off. The answer says which action it was and why. If you start the
   server with `--confirm-in-chat`, all of it goes the way of the code.

**With the code, the server cannot prove that a person answered.** The agent is told to show you the summary and wait, but an
agent that does not could send the code by itself. The same is true of a client that is set to answer the questions of its servers by
itself, whether you know it or not: the server sees a yes. If that matters
to you, have your client ask before each use of `disc_create` and `action_run`, and do not allow them permanently.

In a question, what goes between «» is a name that somebody wrote (a film, a camera, a file). It cannot close those marks: nothing in it
is said by Muninn.

## Privacy

- The agent, and so the provider of its model, sees the paths and names of files, dates, titles and artists of songs, and the titles
  of your films. It sees pictures only with `--previews`.
- Coordinates are never given. Names of places only with `--place-names`; a folder or a film called after a place shows its name anyway.
- **Pictures with texts.** Without `--place-names`, a picture where a place that Muninn worked out can be read (a card, a caption, a
  chapter in a menu, the back of a cover, a page of a photobook, a map) is not sent either. The agent gets its path, the reason and the
  name of the argument. What you or the agent typed does not count. A project does not say who wrote the title of a film or a text that
  was touched later, so those count when they have the name of a place of the film.
- It cannot search by the name of a place either, nor learn from an answer whether a name is the right one.
- The jobs of another server that was allowed more (other folders, pictures, names of places) are not there for one that is allowed less.
- What is in the photo itself, such as a road sign, is not looked at: `--previews` shows it.
- A path must be written inside an allowed folder and still be there after following its links. Links that lead out are left out and
  counted. A film that uses files from other folders is not opened, nor one that names a file with anything but its full path (an
  address of the internet, `../photo.jpg`).
- A picture of more than 250 million pixels is not opened: a small file can hide one that fills the memory. The app has no such limit.
- ffmpeg opens nothing from the network for the agent, and does not follow files that are a list of other files, such as a DASH
  manifest called `video.mp4`.
- File names and song tags are written by others. They reach the agent as data, without control characters, and it is told not to obey
  them. That lowers the risk of a song title that gives orders to the model; it does not remove it.

These rules limit the agent, not other programs. Paths are checked before they are used, so a program running with your permissions
could change a link in between.

## How it works

**Films.** The agent never carries the project. It names a film by its path or its handle and sends edits with the revision it last
saw; an edit for an older revision is refused, and one that fails leaves the film as it was. The film with its edits, and up to 100
steps to undo, stay on disk between conversations. The `.muninn` file changes only with `film.save`. A film that is open in Muninn
cannot be edited from here.

**Scenes.** They are named by their id in `scene.list`; `c012#pair` is the right photo of a diptych, given as `right_photo`. A point or a box on
a photo is 0 to 1 from the top left corner of the upright photo, before it is turned or cropped. Seconds are those of the scene as it is
seen, after its speed.

**Jobs.** What takes time runs in a process of its own, one at a time. It goes on when you close the client; a new conversation finds
it with `job_status`. A job whose process dies is told as failed, and what it had half made is removed.
When a photo or a video cannot go into a film, the answer says it in a few words, and why is in the log of the job
(`agent/jobs/<job>/job.log`, in the folder of the cache).

**Time.** A film may take hours, and it has them: what is made for the agent has no limit of its own while it gets on. The program that draws is stopped only
when it goes 30 minutes without a single new frame in a film (10 for some pictures of it, such as `film_preview`), which is what an effect that never ends
does. The time that the encoder takes to close the file does not count, nor the time the computer was asleep. `job_cancel` stops a job at any time. The app has no limit.

**Your effects.** `effect.save` and `effect.import` compile the code before they ask you, and take only loops that end soon. What you write in the app has no such rule.

**Extras.** What needs an AI model that is not installed says which extra before it starts. `extras.download` asks you and installs it. What
has no download yet (voices that read, subtitles from what is heard, names of towns, removing objects from a video) is
[installed by hand](EXTRAS.md), and the answer says so.

**Pictures.** Every action that paints something answers with the path of the picture, whether the agent got it and, if not, why.

**`verified`.** The result of `disc_create` says whether the finished disc was checked: `yes` (its menus were walked and nothing
was found), `partial` (the same, but some players may not read it fast enough), `not-checked` (nobody could look: [what it
takes](#what-each-thing-needs) is missing, and the question says it before the disc is made) or `no` (problems were found). An AVCHD is `partial` at best: it
has no menus to walk. `verified_reason` says it in words.

## What it can do

There are few tools and many actions: a model chooses worse from a list of hundreds, and reading each one costs it. `actions_list` gives
the actions with their arguments, and `action_run` runs one. These lists are written from the actions themselves.

[MCP_COVERAGE.md](MCP_COVERAGE.md) goes the other way: what a person does in Muninn, with the action for it and whether it has been seen to work.

**looks** changes nothing; **edits** is a step of the film that `film.undo` takes back; **makes files** puts new ones in the output
folder; **free** can be put back; **asks** needs your yes each time.

<!-- actions: written by GuideTests -->

### The tools

| | Permission | |
|---|---|---|
| `muninn_check` | looks | Start here. Which folders are allowed, which disc formats can be made on this computer, what is missing and how to install it, and the themes for films and menus. |
| `actions_list` | looks | Lists all that Muninn can do besides the other tools, with the films and without them. The areas: film (recent films, how long one would be, undo, save, files that moved), settings (style, pace, shape of the picture), section (the parts of a film), scene (its photos and videos: order, length, camera, transitions, what was left out), effect (transitions and effects), music (the songs, Muninn's own, fitting the film to them), audio (the mix), voice (voices over the film), sound (sound effects), subtitles (written or heard), look (light, colour, crop, retouching and removals of a photo, pictures of scenes), video (speed, shake, hidden faces, chapters inside), text (titles and captions), map (the journey), layer (pictures, stickers and blur on top, collages), export (videos, pictures, sound), covers (posters and cases), photobook (printed books), disc (what fits, menus), burn (discs in the drive), library (finding photos by date, person, tag or album, and films from them), clocks (phones with another time), import (cameras and cards), scan (paper photos), media (cleaning a video or a sound), extras (optional downloads), app (state and language), power (turning the computer off at the end). Run an action with action_run. |
| `job_status` | looks | How a long job is going and, when it is over, its result. Jobs go on when the conversation is closed. |
| `job_cancel` | free | Stops a job that is waiting or running. What it had half made is removed. A burn is stopped with burn.cancel. |
| `media_list` | looks | Counts the photos and videos of some folders, with their dates, and lists the songs and the films (.muninn) that are there. The films made here are in the output folder. It gives no pictures and no coordinates. |
| `film_create` | makes files | Makes a film from folders of photos and videos and some songs, and saves it as a .muninn file that Muninn opens. The songs sound in the order given. library.create_film makes one from the library, and film.blank one to put together by hand. *Job.* |
| `film_view` | looks | Opens a film and says what it has: handle, revision, duration, sections and songs. scene.list has its scenes. |
| `film_preview` | looks | Paints moments of the whole film, with its texts, maps and layers, in one picture. look.picture paints the scenes you choose, and disc.menu_preview the menu of a disc. You get the picture only if the person allowed it in the configuration; otherwise give the person the path to look at. *Job.* |
| `disc_create` | **asks** | Makes the image (.iso) of a disc with menus from one or more films. It takes long, and the person has to allow it each time: if the answer has the status needs-permission, nothing has been made; show the summary to the person and, only if they say yes, call again with the confirmation. The result says in 'verified' whether the disc was checked. *Job.* |

### `app`

| | Permission | |
|---|---|---|
| `app.info` | looks | Version and language of Muninn, what it finds on this computer (tools, models, graphics card) with how to get what is missing, and where its licences are. |
| `app.set_language` | free | The language of the answers, of the permissions the person is asked for and of the words Muninn writes in films and discs, from now on in this conversation. The app keeps its own. |

### `audio`

| | Permission | |
|---|---|---|
| `audio.options` | looks | What there is for the sound: voices that read, automatic subtitles, categories of sounds and equalisers that are ready, and what is not installed. |
| `audio.view` | looks | The voices and sounds placed on a section, with their ids and times, how everything is mixed, and the credits that the songs and sounds ask for. |
| `audio.change` | edits | Moves a voice or a sound, or changes how it is heard: volume, fades, curve, noise, equaliser. For what is seen, text.set and layer.set. |
| `audio.remove` | edits | Takes voices or sounds out of the film. |
| `audio.mix` | edits | How the sound of the videos, the music, the voices and the effects are heard together. The answer says how the mix is left. |

### `burn`

| | Permission | |
|---|---|---|
| `burn.drives` | looks | The disc drives, what each can write, and the disc that is in it. |
| `burn.start` | **asks** | Burns an .iso on the disc in the drive. What is on a rewritable disc is lost, and a write-once disc is spent. The person has to allow it each time, once the disc is in. *Job.* |
| `burn.cancel` | **asks** | Stops a burn half way. A write-once disc is ruined by it, so the person has to allow it. |

### `clocks`

| | Permission | |
|---|---|---|
| `clocks.devices` | looks | Which phones and cameras took some photos of the library, and whether their clocks were put right. |
| `clocks.align` | looks | Works out how far the clocks of several phones are from each other, from photos of the same scene. It proposes and changes nothing: clocks.apply does. *Job.* |
| `clocks.same_moments` | looks | With these clocks, which photos of different devices are of the same moment, and which one is the best of each. |
| `clocks.apply` | **asks** | Puts the clocks of some devices right in the library: the dates of their photos change in the whole library, not in the files. clocks.reset undoes it. The person has to allow it each time. |
| `clocks.reset` | **asks** | Dates the photos of some devices by their files again. The person has to allow it each time. |

### `covers`

| | Permission | |
|---|---|---|
| `covers.options` | looks | Kinds of cover with their size, styles and fonts. |
| `covers.propose` | looks | Designs a few covers from the film: it looks for the best pictures and tries several styles. It gives the id of each design and a picture with all of them. *Job.* |
| `covers.open` | looks | Opens the design saved beside the film. |
| `covers.view` | looks | What a design has: texts, style and the ones it could have, colours, palettes and the pictures of the film to choose from. |
| `covers.pictures` | looks | A sheet with the pictures of the film the cover can have, numbered as in covers.view from left to right and from top to bottom. |
| `covers.preview` | looks | Draws one format of a design. |
| `covers.edit` | looks | Changes a design. The answer has the id of the changed one; the one before stays as it was. |
| `covers.export` | makes files | Writes the covers to print and the thumbnail, in the output folder. *Job.* |
| `covers.save` | **asks** | Saves the design beside the film, where Muninn finds it and the booklet takes its look from. |

### `disc`

| | Permission | |
|---|---|---|
| `disc.options` | looks | What a disc can be: formats, blank discs with their size, and the themes of the menu with what each looks like. |
| `disc.estimate` | looks | How big a disc of these films would be, whether it fits and on which blank disc. Nothing is made. |
| `disc.menu_preview` | looks | Paints the pages of the menu of a disc before making it, and walks its buttons as the remote control does. Says what does not fit or cannot be reached. You get the picture only if the person allowed it. |

### `effect`

| | Permission | |
|---|---|---|
| `effect.list` | looks | The transitions there are, by family, and the transitions and effects the person has added, with their ids. |
| `effect.view` | looks | The code of a transition or an effect of the person, to make another one from it. Replacing or deleting one cannot be undone: keep its code first. |
| `effect.import` | **asks** | Adds a transition or an effect from a file to those of the person, for all their films. A picture makes a wipe. Code that does not compile is refused with what the compiler says. Try it on a scene and look at it with film_preview. |
| `effect.save` | **asks** | Adds a transition or an effect written by you to those of the person, for all their films. Code that does not compile is refused with what the compiler says. Try it on a scene and look at it with film_preview. |
| `effect.remove` | **asks** | Deletes a transition or an effect of the person. The films that use it show a plain dissolve, or no effect. |

### `export`

| | Permission | |
|---|---|---|
| `export.options` | looks | What a film can be exported as: profiles, destinations, kinds of file and their settings. With a film, also how big each would be. |
| `export.video` | makes files | Exports the film to a video in the output folder, for what it is wanted for. It takes about as long as the film lasts, or more. *Job.* |
| `export.gif` | makes files | Makes a moving GIF of a moment of the film. *Job.* |
| `export.frames` | makes files | Saves pictures of the film, one every so often, in a new folder. *Job.* |
| `export.sound` | makes files | Saves only the sound of the film: music, voices and all. *Job.* |
| `export.picture` | makes files | Saves one moment of the film as a picture of its full size. *Job.* |

### `extras`

| | Permission | |
|---|---|---|
| `extras.list` | looks | The extras of Muninn (AI models, music and sounds): what each one is for, whether it is installed, how big it is and its licence, and the space left. |
| `extras.download` | **asks** | Downloads extras from the internet and installs them. One that was cut off goes on where it was. *Job.* |
| `extras.remove` | **asks** | Deletes the files of an extra to free space. It can be downloaded again. |

### `film`

| | Permission | |
|---|---|---|
| `film.undo` | edits | Undoes the last edit of the film. |
| `film.redo` | edits | Does again the edit that was undone. |
| `film.save_as` | makes files | Saves the film, with its edits, in a new .muninn file. The first file stays as it was. |
| `film.save` | **asks** | Saves the edits over the film's own file. The person has to allow it each time. |
| `film.copy_with_media` | makes files | Saves a copy of the film with its photos, videos and songs inside, to take it to another computer or to keep it. It can be very big: film.missing_files says how much before. The film you are editing is still the same one. *Job.* |
| `film.missing_files` | looks | The photos, videos and songs of the film that are no longer where they were (film.find_files looks for them), and how big a copy with all of them inside would be (film.copy_with_media). |
| `film.find_files` | edits | Looks in a folder for the files that the film misses, also if they have another name, and links the film to the ones it finds. *Job.* |
| `film.recent` | looks | The films the person opened or saved last in the app, the newest first. Of those outside the allowed folders, only how many there are. |
| `film.estimate` | looks | About how long a film would be with these folders and songs, and which songs would be cut or left out. Nothing is made. |
| `film.blank` | makes files | Makes a film to put together by hand: empty, or with everything in some folders by date, with no choosing, no fitting to the music and no intro. *Job.* |

### `import`

| | Permission | |
|---|---|---|
| `import.devices` | looks | The cameras, phones and cards that are connected, with how many photos and videos are new, and where they are copied to. |
| `import.start` | **asks** | Copies the photos and videos of a camera, phone or card to a folder, and has the library watch it and look through it. Nothing is deleted from the device. The person has to allow it each time. *Job.* |
| `import.set_destination` | **asks** | Changes the folder imports are copied to from now on, also in the app. The person has to allow it. |

### `layer`

| | Permission | |
|---|---|---|
| `layer.options` | looks | Lists the stickers, the particles and the templates of the collages. |
| `layer.view` | looks | Lists the layers over the film with their ids, from the back to the front, and its collages. |
| `layer.add` | edits | Puts a layer over the film: a photo or a video (file), a sticker, particles or a blur, on a scene or at a moment, with any change of layer.set. |
| `layer.set` | edits | Changes a layer: size, place, shape, colours, times, how it comes in and goes out, where it moves to. Only what is given changes. To follow something of a video, video.follow. A voice or a sound is moved with audio.change. |
| `layer.order` | edits | Moves a layer to the front or to the back of the others. |
| `layer.remove` | edits | Takes layers away. |
| `layer.blur_faces` | edits | Finds the faces of a video and puts on each a blur layer that follows it. video.hide_faces does it better and in photos too; this one leaves layers to change one by one. *Job.* |
| `layer.collage_create` | edits | Joins photos in one scene, a collage. Their own scenes go. |
| `layer.collage_set` | edits | Changes a collage: template, space, corners, background, movement and length. Only what is given changes. |

### `library`

| | Permission | |
|---|---|---|
| `library.status` | looks | The library of Muninn: its watched folders inside the allowed ones, how much it has and how much is still to be looked at. |
| `library.find` | looks | Finds photos and videos of the library by what they show, date, person, tag, stars or album, and gives their ids. Only those in allowed folders. |
| `library.item` | looks | All that the library knows of a photo or video: date, size, stars, tags and people. Never its coordinates. |
| `library.facets` | looks | The tags, people, years, albums and, if the person allowed it, places there are to filter by, with how many photos each has. |
| `library.sheet` | looks | Puts up to 24 photos of the library on one sheet, in the order given. You get the picture only if the person allowed it; otherwise give the person the path. |
| `library.rate` | free | Gives stars to photos and videos of the library. The files are not touched. |
| `library.tag` | free | Adds tags to photos and videos of the library, or takes them off, and says which ones changed. The files are not touched. |
| `library.name_person` | free | Gives a name to a person found in the photos. A name somebody already has is refused: use library.join_people for the same person. If it answers cannot-name, use another or leave it to the person at the computer. |
| `library.join_people` | **asks** | Says that two people of the library are the same one. It cannot be undone, so the person has to allow it. |
| `library.hide_person` | **asks** | Takes a person off the list of people. Muninn has no way to bring them back, so the person at the computer has to allow it. |
| `library.create_album` | free | Makes an album of chosen photos, or one that follows a filter. |
| `library.update_album` | free | Changes the name of an album, what is in it, or its filter, and says how to put it back. |
| `library.delete_album` | **asks** | Deletes an album. Its photos stay. The person has to allow it each time. |
| `library.add_folder` | **asks** | Has the library watch a folder, and looks at what is in it. The files are only read. The person has to allow it each time. *Job.* |
| `library.remove_folder` | **asks** | Has the library stop watching a folder: the stars, tags and album places of its photos are lost. The files stay. The person has to allow it each time. |
| `library.scan` | **asks** | Looks again at the watched folders for new, changed and missing files. The person has to allow it each time. *Job.* |
| `library.memories` | looks | Films the library proposes: a trip, a day, a season, a year with somebody. library.create_film makes them. |
| `library.dismiss_memory` | **asks** | Has the library not propose a film again. Muninn has no way to bring it back, so the person has to allow it. |
| `library.create_film` | makes files | Makes a film from photos and videos of the library (some ids, an album, a filter or a memory), as film_create does from folders. *Job.* |

### `look`

| | Permission | |
|---|---|---|
| `look.options` | looks | Lists the filters, image effects, light leaks, frames, art styles and ready curves, and which extras of the photo editor are installed. |
| `look.view` | looks | Says the look of a scene (with its masks, retouches and history, numbered for the other actions) or of the whole film. |
| `look.check` | looks | Looks at a photo: whether it is black and white, too small for the film or crooked, and its faces (numbered from the left) and red eyes when the extra faces is installed. |
| `look.set` | edits | Changes the look of scenes or of the whole film: filter, light, colour, curve, effects, frame, crop, turn, restoration, colour for old photos and art style. Only what is given changes. |
| `look.auto` | edits | Improves the light and colour of photos by itself. *Job.* |
| `look.match` | edits | Makes the light and colour of photos agree with each other. *Job.* |
| `look.import_lut` | edits | Puts a colour filter of a .cube file (a LUT) on scenes or on the whole film. |
| `look.straighten_auto` | edits | Levels the horizon and puts leaning buildings straight, where it is sure of it. |
| `look.mask_add` | edits | Adds a local adjustment to a photo: a gradient, an ellipse or brush strokes. 8 masks at most. |
| `look.mask_select` | edits | Adds a local adjustment to the subject of a photo, to its sky or to its background, chosen by AI. *Job.* |
| `look.mask_set` | edits | Changes a local adjustment: its shape, what it does, more strokes, or switches it off. Only what is given changes. |
| `look.mask_remove` | edits | Takes a local adjustment away. |
| `look.red_eye` | edits | Takes the red out of the eyes of a photo: found by itself, or marked by place. look.set with reset red-eye takes the marks away. |
| `look.retouch_add` | edits | Heals spots of a photo or clones one part of it over another. |
| `look.retouch_change` | edits | Switches strokes of look.retouch_add on or off, or takes them away. |
| `look.portrait` | edits | Smooths the skin and brightens the eyes and teeth of the faces of a photo. *Job.* |
| `look.background_blur` | edits | Blurs what is behind the subject of a photo, as a portrait lens does. *Job.* |
| `look.people` | looks | Finds the people of a photo, numbered from the left, to erase some with look.erase. *Job.* |
| `look.erase` | edits | Takes objects or people out of a photo and fills the hole. Choose them with points, a box, strokes or people. *Job.* |
| `look.erase_change` | edits | Switches removals of look.erase on or off, or brings back what they took out. |
| `look.paste` | edits | Copies the settings of one scene to others. |
| `look.history` | edits | Goes back or forward in the history of a scene, or takes one step out of it. Give go_to or remove. |
| `look.picture` | looks | Paints the scenes you choose as they are in the film, with their texts and layers, in one picture (film_preview goes over the whole film). You get the picture only if the person allowed it in the configuration. *Job.* |
| `look.compare` | looks | Paints a scene before and after its look, side by side, in one picture. You get the picture only if the person allowed it in the configuration. *Job.* |

### `map`

| | Permission | |
|---|---|---|
| `map.options` | looks | Lists the vehicles and their colours. |
| `map.view` | looks | Lists the maps of the film with their numbered places, and the places of its photos that can be added. Places are told by number and by the scenes taken there, and by name if the person allowed it. |
| `map.auto` | edits | Switches the map Muninn makes at the beginning of the film on or off. |
| `map.set` | edits | Changes a map: its places and their order, vehicles, title, look and length. Only what is given changes. Muninn stops refreshing a map changed here. |
| `map.import_route` | edits | Loads the route of a GPX file: the maps follow it, and the photos without a place get one from the time they were taken. |
| `map.clear_route` | edits | Takes the route of the GPX file out of the film. The photos keep their places. |
| `map.corner` | edits | Puts a small map in a corner of photos and videos, with the point of the route they were taken at, or takes it away. It needs a route (map.import_route). |
| `map.online` | edits, off without `--online-maps` | Draws the maps with the detailed streets of an internet service, which learns which area is looked at. |
| `map.offline` | edits | Draws the maps with what comes with Muninn, without the internet. |

### `media`

| | Permission | |
|---|---|---|
| `media.clean` | makes files | Makes a clean copy of a video or a sound: without noise, with an even volume, without shake. The file itself is not touched. *Job.* |

### `music`

| | Permission | |
|---|---|---|
| `music.list` | looks | The songs Muninn brings (the extra 'sounds'), free to use, with their id for film_create and music.add. |
| `music.suggest` | looks | Songs of Muninn that suit a film: with the AI models installed, those that match its photos; without them, those for its theme. *Job.* |
| `music.view` | looks | The songs of a section, in order, with the part of each one that is heard, and how the film and its music go together. |
| `music.listen` | looks | What songs are like before using them: length, beats per minute, mood and energy. The mood is worked out from the sound; the beats need the extra 'beats'. *Job.* |
| `music.reorder` | edits | Changes the order of the songs. The film is put together again: its cuts, the length of its photos and what is placed on it follow the new music. The answer says how it went and what can be done about it. |
| `music.add` | edits | Adds songs: files, or Muninn's own music. The film is put together again: its cuts, the length of its photos and what is placed on it follow the new music. The answer says how it went and what can be done about it. *Job.* |
| `music.remove` | edits | Takes songs out. The film is put together again: its cuts, the length of its photos and what is placed on it follow the new music. The answer says how it went and what can be done about it. |
| `music.set` | edits | Changes one song: its volume and fades, which change nothing else, or the part of it that is heard. The film is put together again: its cuts, the length of its photos and what is placed on it follow the new music. The answer says how it went and what can be done about it. |
| `music.fit` | edits | Makes the film as long as its music, once or from now on, or does what there is to do when it cannot be. While it is fitted, lengths fixed with scene.length can change too when scenes or songs are taken out. |

### `photobook`

| | Permission | |
|---|---|---|
| `photobook.options` | looks | Sizes a photobook and the booklet of a disc can have. |
| `photobook.propose` | looks | Lays out a photobook, or the booklet of the disc, from the photos of the film. It gives the id of the book; nothing is written yet. *Job.* |
| `photobook.view` | looks | The pages of a book: which photos, which template and which others it could have, and what to know before printing. |
| `photobook.preview` | looks | Draws pages of a book. |
| `photobook.edit` | looks | Changes a book. The answer has the id of the changed one; the one before stays as it was. |
| `photobook.export` | makes files | Writes the PDF of a book, ready to print, in the output folder. *Job.* |

### `power`

| | Permission | |
|---|---|---|
| `power.when_done` | **asks**, off without `--power` | Shuts down or suspends the computer once the jobs running and waiting now have ended, a minute later and only if all of them went well. Ask for it after the jobs. It is a job itself: job_cancel stops it, also in that minute. *Job.* |

### `scan`

| | Permission | |
|---|---|---|
| `scan.devices` | looks | The scanners there are. Asking them takes some seconds. |
| `scan.start` | **asks** | Scans the page on the scanner to a picture, and has the library watch its folder. The person has to put the page and allow it each time. *Job.* |

### `scene`

| | Permission | |
|---|---|---|
| `scene.list` | looks | The scenes of a section, one line each: position, id, file, second it begins, seconds it is seen and transition to the next one. By position, by seconds or by id; long films come in parts. |
| `scene.view` | looks | Everything about one scene that is not its look: camera, length, transition, sound, part of the video shown, what hangs on it and why Muninn chose it. |
| `scene.options` | looks | The ready-made camera moves, with their names and what they do. |
| `scene.left_out` | looks | The photos and videos left out of the section, with the reason. scene.bring_back puts them in. |
| `scene.search` | looks | Finds photos of the section, and of those left out, by what they show, their date, who is in them or, if the person allowed the names of places, their place. |
| `scene.people` | looks | The people who appear in two or more photos of the section, by number. scene.search finds their photos. |
| `scene.prepare_search` | looks | Looks at what there is in the photos added by hand, so that scene.search finds them by what they show. *Job.* |
| `scene.move` | edits | Moves scenes, together, in front of another one or to the end. |
| `scene.remove` | edits | Takes scenes out of the film. They go to the ones left out (scene.left_out), so they can come back. |
| `scene.copy` | edits | Copies scenes with their texts and layers, in the same section or in another one. |
| `scene.split` | edits | Cuts a photo or a video in two scenes. What hangs on it stays with the half it is on. |
| `scene.length` | edits | Sets how long photos (and maps and collages) are seen, or gives the choice back to Muninn. In a film fitted to its music (music.fit) a fixed length can still change when scenes or songs are taken out later; without the fit it stays. For a video, scene.trim. |
| `scene.trim` | edits | Chooses the part of a video that is shown. |
| `scene.add_media` | edits | Puts photos and videos in the section, each one in its place by date. Long videos are cut to their best moments if settings.view says so. *Job.* |
| `scene.bring_back` | edits | Puts back photos and videos that were left out. *Job.* |
| `scene.camera` | edits | Sets the camera move of photos and videos: still, a ready-made move or the places it goes through. For the faces or the automatic move, scene.auto_camera. |
| `scene.auto_camera` | edits | Gives photos the move that Muninn works out: the automatic one, or one that goes to the faces. *Job.* |
| `scene.panorama` | edits | Chooses how a very wide photo is shown: crossing it or whole. |
| `scene.find_panoramas` | looks | Finds neighbouring photos that overlap, taken to be joined in a panorama. *Job.* |
| `scene.join_panorama` | edits | Joins photos that overlap in one wide picture, which takes the place of the first. The photos are left out of the film. *Job.* |
| `scene.pair` | edits | Two upright photos side by side in one scene: joins them, splits them or swaps them. *Job.* |
| `scene.motion` | edits | For photos that a phone took with a short clip: plays the clip or not, with its sound or without it. |
| `scene.depth` | edits | Shows photos in 3D: what is in front moves against what is behind. |
| `scene.transition` | edits | Changes how scenes give way to the next one: which transition, how long, a plain cut or some at random. |
| `scene.vary_transitions` | edits | Has Muninn choose the transitions of the section again. Those chosen by hand stay. |
| `scene.sound` | edits | Sets how loud videos are, and how loud the music is under them. |
| `scene.opening` | edits | The slide the film opens with: its title, its small line and how it gives way to the first scene. |
| `scene.find_moments` | looks | Finds the best seconds of a video, with a score and what is good about them. scene.keep_moments cuts the scene to them. *Job.* |
| `scene.keep_moments` | edits | Cuts a video to the parts given. Several parts make several scenes, one after the other. |

### `section`

| | Permission | |
|---|---|---|
| `section.add` | edits | Adds the sections of another film at the end of this one, with their music and style. They take the picture shape of this film. film_view says how long each section is. *Job.* |
| `section.rename` | edits | Changes the name of a section. |
| `section.move` | edits | Puts a section in another place. The others keep their order. |
| `section.remove` | edits | Takes a section out of the film, with everything in it (film.undo brings it back). The last one stays. |
| `section.move_scenes` | edits | Moves scenes to the end of another section. Both sections are fitted to their music again. |

### `settings`

| | Permission | |
|---|---|---|
| `settings.view` | looks | What a section is like: style, times, shape, opening slide and what Muninn does by itself. A time that is not there is automatic. |
| `settings.options` | looks | The styles a film can have, with what they feel like, and the shapes of its picture. |
| `settings.set` | edits | Changes the name, the style, the pace, the times and how added media are treated. Only what is given changes, all in one step. |
| `settings.shape` | edits | Changes the shape of the picture of the whole film, or how what does not fit in it is cut. Every photo is framed again. *Job.* |
| `settings.automatic` | edits | Switches on or off what Muninn does by itself in a section: pairs of upright photos, photos in 3D and cuts that follow the parts of the songs. The answer says how many scenes changed. *Job.* |

### `sound`

| | Permission | |
|---|---|---|
| `sound.list` | looks | The sound effects and ambiences Muninn brings (the extra 'sounds'), free to use, with their id for sound.add. |
| `sound.add` | edits | Puts a sound of sound.list on the film, once or several times. |

### `subtitles`

| | Permission | |
|---|---|---|
| `subtitles.view` | looks | The subtitles of a section, with their ids and times, and how they look. |
| `subtitles.generate` | edits | Writes the subtitles of what is said in the videos and the voices of the film, in the place of those there are. It listens on this computer, and may take as long as the film. *Job.* |
| `subtitles.write` | edits | Adds subtitles written by you. |
| `subtitles.change` | edits | Corrects the words or the times of subtitles. |
| `subtitles.remove` | edits | Takes subtitles out. |
| `subtitles.style` | edits | How the subtitles look, where they are, and whether they are painted on the picture. |
| `subtitles.save` | makes files | Writes the subtitles of a section in an .srt file, for other programs. |

### `text`

| | Permission | |
|---|---|---|
| `text.options` | looks | Lists the text templates and the fonts. |
| `text.view` | looks | Lists the texts of the film with their ids, the automatic ones, the credits and the chapters. Words that name a place are left out unless the person allowed it. |
| `text.add` | edits | Puts a text over the film, on a scene or at a moment, with a template and any change to it. |
| `text.set` | edits | Changes a text: words, look, place, times, how it comes in and goes out. Only what is given changes. An automatic text changed by hand is no longer refreshed. |
| `text.remove` | edits | Takes texts away. An automatic one comes back when Muninn refreshes them: switch it off with text.automatic. |
| `text.automatic` | edits | Switches the captions of the chapters and the credits on or off, and changes them. |
| `text.chapter_name` | edits | Names a chapter of the film (its menu on the disc has it too). |
| `text.suggest` | looks, off without `--place-names` | Suggests words for a scene, a chapter or the film, from its places, its dates and what its photos show. Nothing changes. *Job.* |

### `video`

| | Permission | |
|---|---|---|
| `video.options` | looks | Lists the ready speed ramps and sound levels, and what this computer can do with videos. |
| `video.view` | looks | Says how a video is: speed, turns, sound, hidden faces, removals, chapters inside it and what follows something of it, numbered for the other actions. |
| `video.check` | looks | Measures whether a video shakes, and says how long its file is. |
| `video.set` | edits | Changes the speed of videos, their direction, stabilisation, noise and turns. Only what is given changes. |
| `video.freeze_frame` | edits | Stops the picture at a moment for some seconds: cuts the video there and puts a photo of that frame in between. |
| `video.save_frame` | makes files | Saves a frame of a video as a photo in the output folder, without the texts and layers of the film. export.picture saves a moment of the film. |
| `video.separate_sound` | edits | Sets apart the voices, the music and the noise of the own sound of a video, and gives each a level. *Job.* |
| `video.hide_faces` | edits | Finds the faces of a video or a photo and hides them, following each one: all, only some people, or everybody but them. *Job.* |
| `video.hide_region` | edits | Hides a place of a video or a photo that is not found as a face (a number plate, a face from behind) and follows it. The faces of the scene are hidden too, unless video.hide_faces chose some; it needs the extra faces to check them when the film is made. To hide only the place, or without the extra: layer.add with blur, and video.follow. *Job.* |
| `video.face_change` | edits | Shows or hides one of the faces found, or takes away a place added by hand. |
| `video.erase` | edits, off without `--video-erase` | Takes an object out of a video and fills what was behind. Slow, and its optional extra is not for commercial use, so the person allows it in the configuration. *Job.* |
| `video.erase_change` | edits, off without `--video-erase` | Switches removals of video.erase on or off, takes them away or does them again. *Job.* |
| `video.chapter_add` | edits | Puts a chapter inside a video. It is a chapter of the film and of the menu of its disc. |
| `video.chapter_change` | edits | Renames a chapter inside a video, or takes it away. Give title or remove. |
| `video.follow` | edits | Makes a text or a layer follow something that moves in a video. *Job.* |
| `video.follow_change` | edits | Puts right the path that a text or a layer follows, smooths it, or stops following. |

### `voice`

| | Permission | |
|---|---|---|
| `voice.say` | edits | Has a voice of Muninn read a text over the film. It is made on this computer. *Job.* |
| `voice.add` | edits | Puts sound files with a voice over the film. (A voice cannot be recorded from here.) |

<!-- end of the actions -->

### Good to know

- **New songs put the film together again**, as in the editor: its cuts, the length of its photos and what is placed on it follow the
  music. The answer says how long it is now, which songs were left out or cut, and what can be done about it. `lengthen_film` makes the film
  as long as all the songs, in the same step. What Muninn repeats to fill a film has `repeated_by_muninn`, no position, and cannot be changed.
- **Several sections.** Each action says which one it is for with `section`; without it, an edit of a film with several is refused. Seconds
  are those of the section.
- **`also`**, in the answer of every edit, tells what came with it and was not asked for: `seconds_before` (the length the film
  had), `no_longer_there` (songs, texts, layers and sounds that are gone, such as the texts of a scene that is taken out) and `moved` (those that begin at
  another time). It is not there when nothing else changed.
- **`notes`** tells what is right but not expected: other photo lengths after new songs, or more voices than fit in the film.
- **Voices** are read by Muninn (`voice.say`, only in Spanish) or come from a file (`voice.add`). Recording is done in the app.
- **A film that the app left halfway** through a change (it was closed at once) is put together when the agent opens it, as when Muninn does.
- **What the agent sees of the library.** Only what is inside the allowed folders and the output folder. Of the rest it is told how many
  there are, and nothing else: an id, an album or a person of the rest is answered as one that does not exist. Tags, people and albums
  are counted over what it sees. A folder it asks to watch has to be inside an allowed one, and `library.scan` reads only the files of
  the folders the question names.
- **Searching.** `text` is what the photos show, and dates. The names of people, tags and places go in their own fields, and `place`
  needs `--place-names`: otherwise the agent could guess names by counting what it finds.
- **Naming people.** The library joins two people who get the same name, for good, so the agent cannot give a name that somebody has:
  - `name-taken`: somebody it can see has it. If they are the same person, `library.join_people` asks you, and names both.
  - `cannot-name`: Muninn does not say why. The agent can use another name, or leave it to you: you give it in Muninn.
- **Putting back.** Stars, tags and albums answer with what there was. The filter an album had comes as `put_back`, which
  `library.update_album` takes for 14 days, also when it has something the agent may not see.
- **Imports.** What is imported or scanned is looked through in the same job, as in the app, so it has the date it was taken and can be found.
- **Covers and books** are designs with an id. A change gives a new id and leaves the one before as it was. They are kept for 14 days.
  Nothing is written until `covers.export`, `photobook.export` or `covers.save`, which puts the design beside the film.
- **The menu of a disc** starts as in the app: the look goes with the theme of the first film, and on a Blu-ray it moves and plays the
  first song. `menu` changes it (`moving`, `silent`, `theme`...).
- **Burning.** The question has the drive, the disc that is in it and whether what it has will be lost. `job_cancel` does not stop a
  burn; `burn.cancel` does, and asks, because a write-once disc is ruined.
- **`--power`** lets the agent ask to shut down or suspend the computer when its jobs end; you are asked each time as well. There is one
  minute to stop it with `job_cancel`. Your yes is for the jobs there are when you are asked: it does nothing if one of them fails or is
  cancelled, or if another one comes after. It does not know what the app is doing.
- **Downloads** go to the folders the app uses by default, and are checked with their SHA-256. A folder for the models chosen in the app is not
  known here.

## Limits

- What needs a person in front of the screen stays in the app: recording a voice, playing the film, drawing with the pointer. So do the
  settings of the app itself: its favourite transitions (here they are given each time), the folder of the extras, the list of recent films.
- Jobs go one after another in the order they were asked for. They can be stopped, not paused or put in another order.
- The app and the agent do not work on the same film at once, and share no queue: do not make a disc in both at the same time.
- A film packed with its photos (a copy for another computer) must be opened once in Muninn first: they are unpacked into a folder of
  yours, and looking at a film writes nothing there.
- Processes of a job that was killed are cleaned up on Linux only.
- The recent films are read from the file of the app, in the folder Electron gives it. The app has to use the usual folder, or both the
  same `MUNINN_USER_DATA`.
- It has been used on Linux. On Windows only its tests have been run, without those that paint or need the AI models. macOS compiles the same
  code, and nobody has tried it there.

## Adding an area

An action is declared once, and the tools, `actions_list`, the checks and the jobs work from that. `music.reorder` is the example:

1. **The rule**, in `app/src/agent/musicRules.ts`: a name, the check of what the agent sent, and a call to the function of `app/src/lib`
   the editor uses. It gives back the project and what the engine has to do next, the same step the editor passes to `session.edit`.
2. **The declaration**, in `src/Muninn.Server/Mcp/Areas/MusicArea.cs`: the arguments, as a record, and
   `AgentAction.Edit<ReorderArgs>("music.reorder", "...")`.
3. **Its line** in the table of `ActionTableTests`: name, effect, permission and paths. Whoever reviews it compares that line with the code.
   `MUNINN_WRITE_GUIDE=1 dotnet test tests/Muninn.Server.Tests --filter GuideTests` writes the list of this page again.

An edit of several steps, or one that a method of the engine makes, is one step to undo too: `FilmSessions.EditAsync` with a function that works on
a `FilmDraft`. The areas that change scenes or songs use `MontageSupport.EditAsync`, which also tells the new scenes and the notes. An edit of
the sections themselves is an `Arrange` rule. What only reads goes in `READS` when it is about a section of a film, and in `QUERIES` when it is
something else the app decides (a download, the parameters of an export).

`FilmSessions` does the rest: revision, lock, rule, `project.update`, check of the files it uses, and a step to undo. If the film is
the same afterwards, `changed` is false and there is no new revision and no step: a rule does not have to look at it (`applied`,
`isSameFilm`). An area is one file in `Areas/` and one line in `AgentRegistry.Default`.

**When something fails.** The edits of an action are kept only when its answer has been written and checked. If the action fails
before, or `AgentAnswer` refuses its answer, the film is as it was. What cannot be forgotten (a file with its final name, a disc, a
change in the library) turns any later error into `already-done`, which says so and names the files. `AgentFiles`,
`FilmSessions` and the engine take note of it; an action does nothing for it.

An action that is not an edit has a handler (`AgentAction.Create`), or a plan if it is a long job or asks for permission
(`AgentAction.Planned`): the plan checks everything and says what it is about to do, and returns the work apart. This one makes a
picture, and replaces one only if it is told to:

```csharp
// before
public sealed record CoverArgs
{
    [AgentPath(PathRole.Film)]
    public required string Film { get; init; }

    [AgentPath(PathRole.NewFile, ".png")]
    public required string Target { get; init; }
}

yield return AgentAction.Create<CoverArgs>("cover.make", "Makes the cover.", async (context, args, ct) =>
{
    ...
    return new AgentReply(new { path = target, title = Untrusted.Text(film.Project.Name), place = context.Place(place), note = Loc.T("mcp.cover.note") });
});

// after
public sealed record CoverArgs
{
    [AgentPath(PathRole.Film)]
    public required CheckedPath Film { get; init; }            // the type changes, the attribute does not

    [AgentPath(PathRole.OutputFile, ".png")]                   // NewFile if it never overwrites
    public required CheckedPath Target { get; init; }

    [Description("Replace the file if it is there. The person has to allow it.")]
    public bool Overwrite { get; init; }
}

yield return AgentAction.Planned<CoverArgs>(
    "cover.make",
    "Makes the cover.",
    EffectOf<CoverArgs>.When(a => a.Overwrite, AgentEffect.Overwrites, otherwise: AgentEffect.MakesFiles),   // usually just AgentEffect.Reads, MakesFiles...
    longJob: false,
    async (context, args, ct) =>
    {
        ...
        return new AgentPlan(
            async token => new AgentReply(new { path = Out.Path(target), title = film.Project.Name, place = Out.Place(place), note = Out.Say(Loc.T("mcp.cover.note")) }),
            Summary: new[] { Loc.T("mcp.ask.cover", ("path", args.Target)) },
            Binding: film.Fingerprint);
    });
```

**Arguments.** Numbers (`int`, `long`, `double`), `bool`, enums, texts with `[AgentText]`, `CheckedPath` with `[AgentPath]`, lists of
those, and records declared beside the action, with the same rules inside. Nothing else: with a type of the engine, a dictionary, a
list of lists or free JSON the server does not start. Only the gate makes a `CheckedPath`. It can be used where a `string` is needed
(a list of them needs `.Select(p => p.Value)`), and a path worked out later goes through `context.Paths.Check(role, path, extension)`.

**Effect.** `AgentEffect` has no usual value, and the permission cannot be chosen apart. The server does not start if an action that
has to ask is made with `Create`, if one that takes a file to write says that it only reads, or if one that turns the computer off
has no `setting:`. Any action can have a `setting:` besides.

A false effect is stopped when the action runs, with an `InvalidOperationException` that says what was missing (the agent gets
`internal`, and the reason is in the log):

- **The engine.** `EngineMethods` says what each method does. An action may call only what its effect covers, and a method that is not
  in the list cannot be called. One that writes a file is judged by where it writes: the state of the server is free, a new file in
  the output folder is `MakesFiles`, a file that is there or one in an allowed folder is `Overwrites`, and anywhere else is never.
- **The plan only looks.** Until the plan is made nobody has said yes, so in it every action is `Reads`. The work goes in the function
  the plan returns.
- **The disk.** An area does not use `File`, `Directory`, `Process` or `HttpClient`, nor what saves projects: `context.Files`
  (`AgentFiles`) reads what may be read and writes what the effect covers. `AreaCodeTests` reads the compiled code of `Areas/` and
  fails with the name of what it finds. If there is no other way, the line goes in its `Reviewed` list with the reason, and another
  person reads it.

**Answers.** An anonymous object, or a record declared in `Muninn.Server.Mcp`, with the fields the agent needs. `AgentAnswer` cleans and
checks it on its way out:

| In the answer | What goes out |
|---|---|
| a `string` | Taken for something others wrote: one line, 120 characters. `Untrusted.Text` is not needed |
| `Out.Say(text)` | A sentence of Muninn, up to 1500 characters |
| `Out.Path(path)`, or a `CheckedPath` | The path as it is |
| `Out.Place(name)` | Only with `--place-names`, also when an old job is read. Titles of chapters are places |
| an object of the engine, JSON, a dictionary | An error: pick the fields |
| a field declared as `object` | Looked at by what it has, when it has fields. With a text, a place, a path or a sentence, an error |
| a field called `lat`, `lon`, `gps`... | An error, always. A `bool` such as `has_gps` can go |
| a `string`, a sentence or a list of `object` in a field called `place`, `city`, `country`, `chapter`... | An error: it needs `Out.Place`. The same for the `name`, `title` or `label` of an object in one |
| an `AgentImage` | Only with `--previews`, and only a file of the server's state or of the allowed folders. Without `--place-names`, only if it says `NoPlaces: true` |

**Pictures with texts.** `PaintedPlaces` is the one that knows whether a picture shows a place Muninn worked out: `InFilm` (a film or one
moment), `InMenu`, `InCover`, `InBook`; for anything else, `NamesIn` the project and `IsNamed` for each text that nobody typed. The result
goes in `NoPlaces` of the `AgentImage`, and `image.WhyNot(settings)` is the note for the answer. One that says nothing is not sent.

**Maps.** Whatever draws a film draws `OnlineMaps.Drawn(settings, film)`, and puts `AreaTools.Maps(context, film)` in its answer.

**Files in a project.** Every text of the model of a project is classified in `ProjectFiles`: a file, or not. A field that is added to
the model makes `EveryTextOfTheProjectIsClassified` fail until somebody says which, and the films that use it are not opened for the
agent until then.

**Why the rules run in a process of their own.** Many edits of the app exist only in TypeScript. Writing them again in C# would leave
two versions of each. So the server starts that code, bundled in one file, with the Electron that Muninn ships working as plain Node
(or with `node`). It takes a fraction of a second and about 100 MB, needs no window, and keeps nothing: if it dies it is started
again. Rules that already live in the engine are called there.
