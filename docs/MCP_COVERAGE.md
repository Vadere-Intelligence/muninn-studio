# What a person does in Muninn, and the agent

The 206 things a person can do in the app, counted from its screens, with the action an agent has for each ([MCP.md](MCP.md)) and whether
**somebody has seen it work through the server**. An agent that had not written the code tried them on 28 December 2026, on one Linux computer without AI
models, burner or scanner and with photos that were drawn, and looked at the result in the film, in a picture or in a file. That an action exists is no
proof that it works, so those that could not be shown are told apart. Whoever tries one of them can change its row.

| | |
|---|---|
| **Shown**: it gave its result | 149 |
| **Partly** | 10 |
| **Not shown**: it needs a model, a device or a download that was not there. The actions exist, and what they answer without it was seen | 31 |
| **Screen**: only makes sense in the app, or the agent does it another way | 16 |

## Start and create

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 1 | Check the computer | `muninn_check`, `app.info` | shown | |
| 2 | Copy the technical report | | screen | the agent has the same from `app.info` |
| 3 | Choose a folder and see what is in it | `media_list` | shown | |
| 4 | Add songs of one's own | `film_create`, `music.add` | shown | |
| 5 | Filter and use the music of Muninn | `music.list`, `music.add` | not shown | the sound library was not there |
| 6 | See the songs suggested | `music.suggest` | not shown | the sound library was not there |
| 7 | "Choose for me" | `music.suggest`, `film_create` | not shown | the sound library was not there |
| 8 | Take out or order songs before creating | `film_create` | shown | |
| 9 | Lengthen the list until it covers the film | `film_create`, `music.fit` | partly | songs were repeated; the other ways of lengthening had nothing to do |
| 10 | Choose style or theme | `settings.options`, `film_create` | shown | |
| 11 | Set pace, seconds per photo, opening, photos in motion | `film_create`, `scene.opening` | shown | the opening, afterwards with `scene.opening` |
| 12 | See how long it would be | `film.estimate` | shown | |
| 13 | Create the film | `film_create` | shown | |
| 14 | Cancel while it is being created | | screen | `job_cancel` |
| 15 | Start from nothing | `film.blank` | shown | |
| 16 | See, open or forget recent films | `film.recent` | partly | listed; it cannot forget one |
| 17 | Open a film | `film_view` | shown | |
| 18 | Open with a double click or by dragging | | screen | `film_view` with the path |

## Memories

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 19 | See the memories proposed | `library.memories` | shown | |
| 20 | Dismiss one | `library.dismiss_memory` | shown | |
| 21 | Make the film of a memory | `library.create_film` | shown | |

## Library

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 22 | See its state and folders | `library.status` | shown | |
| 23 | Add a folder | `library.add_folder` | shown | |
| 24 | Take a folder out | `library.remove_folder` | shown | |
| 25 | Scan | `library.scan` | shown | |
| 26 | Search, filter and sort | `library.find` | shown | |
| 27 | See the details of a photo | `library.item` | shown | |
| 28 | Give stars | `library.rate` | shown | |
| 29 | Put or take tags | `library.tag` | shown | |
| 30 | Name, hide or join people | `library.name_person`, `library.hide_person`, `library.join_people` | not shown | needs faces, from a model |
| 31 | Make or change albums, also smart ones | `library.create_album`, `library.update_album` | shown | |
| 32 | Delete an album | `library.delete_album` | shown | |
| 33 | Make a film with the selection | `library.create_film` | shown | |
| 34 | Select with the mouse, fold sections | | screen | actions take lists of ids |

## Import, clean, several phones

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 35 | Import from a camera, phone or card | `import.devices`, `import.start` | shown | |
| 36 | Change the folder of the imports | `import.set_destination` | shown | |
| 37 | Scan paper photos | `scan.devices`, `scan.start` | not shown | no scanner |
| 38 | Clean a file (noise, volume, shake) | `media.clean` | shown | |
| 39 | See which phones the photos come from | `clocks.devices` | shown | |
| 40 | Align the clocks by what the photos show | `clocks.align`, `clocks.same_moments` | partly | ran, and found no pairs in photos that were drawn |
| 41 | Group phones and apply the difference | `clocks.apply` | shown | |
| 42 | Go back to the clocks there were | `clocks.reset` | shown | |

## Sections

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 43 | Change tab | | screen | each action says its section |
| 44 | See the sections and how long they are | `film_view` | shown | |
| 45 | Add one put together or empty | `section.add`, `film_create`, `film.blank` | shown | |
| 46 | Bring in another saved film | `section.add` | shown | |
| 47 | Rename | `section.rename` | shown | |
| 48 | Change the order | `section.move` | shown | |
| 49 | Take one out | `section.remove` | shown | |
| 50 | Move scenes to another section | `section.move_scenes` | shown | |
| 51 | Edit one without touching the others | `section.add` | shown | |

## Storyboard and timeline

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 52 | Reorder scenes, one or several | `scene.move` | shown | |
| 53 | Take scenes out | `scene.remove` | shown | |
| 54 | Split a scene | `scene.split` | shown | |
| 55 | Duplicate | `scene.copy` | shown | |
| 56 | Copy and paste scenes | `scene.copy`, `section.move_scenes` | shown | |
| 57 | Trim by the edges | `scene.trim`, `scene.length` | shown | |
| 58 | What comes after moves with it | `scene.trim` | shown | |
| 59 | Move or stretch texts, layers and sounds | `text.set`, `layer.set`, `audio.change` | shown | |
| 60 | Add photos and videos | `scene.add_media` | shown | |
| 61 | Add a whole folder by hand | `scene.add_media` | shown | |
| 62 | Long videos trimmed by themselves when added | `scene.add_media`, `settings.automatic` | shown | |
| 63 | Bring back from "Left out" | `scene.left_out`, `scene.bring_back` | shown | |
| 64 | Search in the film by text or person | `scene.search`, `scene.people` | partly | by date only (year, month or day): words and people need models |
| 65 | Prepare the search | `scene.prepare_search` | not shown | needs a model |
| 66 | Zoom, snap, drag, select several | | screen | actions take scenes and seconds |
| 67 | Watch the film | | screen | `film_preview` and `look.picture` paint moments |

## Inspector of the scene

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 68 | Fixed or automatic length | `scene.length` | shown | |
| 69 | Camera still or moving: points, holds, speed, zoom | `scene.camera` | shown | |
| 70 | Go to the faces | `scene.auto_camera` | not shown | needs a model |
| 71 | Back to the automatic camera | `scene.auto_camera` | shown | |
| 72 | Camera of several scenes | `scene.camera` | shown | |
| 73 | Fit the length to the camera move | `scene.camera` | shown | |
| 74 | Travel along a panorama | `scene.panorama` | shown | |
| 75 | Join several photos in a panorama | `scene.find_panoramas`, `scene.join_panorama` | not shown | needs OpenCV, installed by hand |
| 76 | Join, separate or swap a pair | `scene.pair` | shown | |
| 77 | Motion photo: mode, sound, stabilise | `scene.motion` | shown | |
| 78 | 3D of a photo | `scene.depth` | not shown | needs a model |
| 79 | Copy and paste settings | `look.paste` | shown | |
| 80 | "Why?" this photo was chosen | `scene.view` | shown | |
| 81 | Transition: which, how long, fixed, cut | `scene.transition`, `scene.options` | shown | |
| 82 | Random transitions, or the same for all | `scene.vary_transitions`, `scene.transition` | shown | |
| 83 | Opening slide: text, photo, on or off | `scene.opening` | shown | |
| 84 | Suggest a title and texts | `text.suggest` | not shown | needs a model |
| 85 | Volume of the video and of the music in a scene | `scene.sound` | shown | |
| 86 | Keep the best moments | `scene.find_moments`, `scene.keep_moments` | shown | |

## Settings of the film

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 87 | Change style or theme | `settings.set` | shown | |
| 88 | Automatic or fixed pace | `settings.set` | shown | |
| 89 | Shape and automatic crop | `settings.shape` | shown | |
| 90 | Vary the transitions | `scene.vary_transitions` | shown | |
| 91 | Favourite and banned transitions | | screen | they are given each time to `scene.vary_transitions` |
| 92 | "Another version" | `film_create` | partly | one pair of versions, which differed only in the transitions |
| 93 | Upright photos two by two by themselves | `settings.automatic` | shown | |
| 94 | 3D by itself | `settings.automatic` | not shown | needs a model |
| 95 | Structure by the music | `settings.automatic` | not shown | needs a model |
| 96 | What to do with long videos | `settings.automatic` | shown | |
| 97 | Name of the film | `settings.set` | shown | |

## Photo editor

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 98 | Automatic improvement | `look.auto` | shown | |
| 99 | Match tones between photos | `look.match` | shown | |
| 100 | Filter, strength and fine settings | `look.set`, `look.options` | shown | |
| 101 | Effects, light leaks and frame | `look.set` | shown | |
| 102 | Image effects | `look.set` | shown | |
| 103 | Curve, colour mixer, wheels | `look.set` | shown | |
| 104 | Linear, radial and brush masks | `look.mask_add`, `look.mask_set`, `look.mask_remove` | shown | |
| 105 | Mask of the subject or the sky | `look.mask_select` | shown | |
| 106 | Import a LUT filter | `look.import_lut` | shown | |
| 107 | Crop, turn, straighten | `look.set`, `look.straighten_auto` | shown | |
| 108 | Perspective | `look.set` | shown | |
| 109 | Red eyes | `look.red_eye` | shown | |
| 110 | Restore and enlarge | `look.picture` | not shown | needs a model |
| 111 | Colourise | `look.picture` | not shown | needs a model |
| 112 | Art style | `look.picture` | not shown | needs a model |
| 113 | Blur the background | `look.background_blur` | not shown | needs a model |
| 114 | Erase objects or people | `look.erase`, `look.erase_change`, `look.people` | not shown | needs a model |
| 115 | Remove spots or clone | `look.retouch_add`, `look.retouch_change` | shown | |
| 116 | Portrait | `look.portrait` | not shown | needs a model |
| 117 | History of the retouching | `look.history` | shown | |
| 118 | Before and after, loupe, histogram | `look.compare`, `look.check` | screen | `look.compare` paints before and after |
| 119 | Look of the whole film | `settings.set`, `look.set` | shown | |
| 120 | Take all the changes out | `look.set` | shown | |

## Video

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 121 | Speed | `video.set` | shown | |
| 122 | Speed ramp | `video.set`, `video.options` | shown | |
| 123 | Backwards, turn, flip, noise, stabilise | `video.set` | shown | |
| 124 | Freeze a frame | `video.freeze_frame` | shown | |
| 125 | Save a frame | `video.save_frame` | shown | |
| 126 | Erase an object of the video | `video.erase`, `video.erase_change` | not shown | needs a model |
| 127 | Blur faces | `video.hide_faces`, `video.face_change`, `video.hide_region` | not shown | needs a model |
| 128 | Separate voice and music | `video.separate_sound` | not shown | needs a model |
| 129 | Fix a text or layer to something that moves | `video.follow`, `video.follow_change` | partly | ran; the path was not looked at |
| 130 | Chapters inside the video | `video.chapter_add`, `video.chapter_change` | shown | |
| 131 | Warning of a shaky video | `video.check` | shown | |

## Imported effects

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 132 | See the catalogue | `effect.list`, `effect.view` | shown | |
| 133 | Import or save an effect | `effect.import`, `effect.save` | shown | |
| 134 | Delete an effect | `effect.remove` | shown | |

## Texts, credits and map

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 135 | Add a text with a template | `text.add`, `text.options` | shown | |
| 136 | Edit, move, animate, take out | `text.set`, `text.remove` | shown | |
| 137 | Automatic captions and credits | `text.automatic` | shown | |
| 138 | Name of a chapter | `text.chapter_name` | shown | |
| 139 | Automatic map, yes or no | `map.auto` | shown | with a GPX |
| 140 | Stops, vehicle and style | `map.set`, `map.options` | shown | with a GPX |
| 141 | Detailed map from the internet | `map.online`, `map.offline` | partly | the switch; no map was fetched |
| 142 | Import or take out a GPX | `map.import_route`, `map.clear_route` | shown | |
| 143 | Small map in a corner | `map.corner` | shown | |

## Layers

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 144 | Sticker, photo, video, logo, particles, blur | `layer.add`, `layer.options` | shown | |
| 145 | Size, blend, mask, chroma key, animation | `layer.set` | shown | |
| 146 | Order and take out | `layer.order`, `layer.remove` | shown | |
| 147 | Split screen | `layer.add`, `layer.set` | shown | |
| 148 | Hide the faces of a photo | `layer.blur_faces` | not shown | needs a model |
| 149 | Make a collage | `layer.collage_create` | shown | |
| 150 | Edit its cells and gaps | `layer.collage_set` | shown | |

## Sound

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 151 | Record the voice | | screen | `voice.add` takes a recording |
| 152 | Voice that reads | `voice.say` | not shown | needs voices, installed by hand: the agent cannot get them |
| 153 | Import a sound file | `voice.add`, `sound.add` | shown | |
| 154 | Use a sound of the library | `sound.list`, `sound.add` | not shown | the sound library was not there |
| 155 | Move, trim, fades, curve, equalise, remove noise | `audio.change`, `audio.remove` | shown | |
| 156 | Add, take out or order songs | `music.add`, `music.remove`, `music.reorder` | shown | |
| 157 | Trim, loop and volume of a song | `music.set` | shown | |
| 158 | Mute, solo, music down under a voice, equalise a track | `audio.mix` | shown | |
| 159 | Fit the film to the music | `music.fit` | shown | |
| 160 | Remedies when it does not fit | `music.fit` | shown | |
| 161 | Make subtitles from what is heard | `subtitles.generate` | not shown | needs whisper, installed by hand: the agent cannot get it |
| 162 | Correct subtitles and their style | `subtitles.change`, `subtitles.style`, `subtitles.write` | shown | |
| 163 | Save an SRT | `subtitles.save` | shown | |
| 164 | Credits of the music | `text.automatic` | shown | |

## Undo, save and relink

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 165 | Undo and redo | `film.undo`, `film.redo` | shown | |
| 166 | Save, and save by itself | `film.save`, `film.save_as` | shown | |
| 167 | Save a copy with its files inside | `film.copy_with_media` | shown | |
| 168 | Know how big it will be | `film.missing_files` | partly | was told only after copying. Since then `film.missing_files` says it before, which has only been tried by its test |
| 169 | See what is missing and link it again | `film.missing_files`, `film.find_files` | shown | |
| 170 | Close the film | | screen | a film is not open for anybody |

## Export

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 171 | Export a video with a profile | `export.video`, `export.options` | shown | |
| 172 | See limits and size | `export.options` | shown | |
| 173 | For WhatsApp, Telegram, the television... | `export.video` | shown | |
| 174 | A video for each section | `export.video` | shown | |
| 175 | GIF, frames or only the sound | `export.gif`, `export.frames`, `export.sound` | shown | |
| 176 | A picture of a moment | `export.picture` | shown | |
| 177 | Cancel | `job_cancel` | shown | |
| 178 | Open the folder, the file or YouTube | | screen | answers give the path |

## Discs and burning

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 179 | See whether it fits | `disc.estimate` | shown | |
| 180 | Make a Blu-ray, UHD, DVD or AVCHD | `disc_create` | shown | |
| 181 | Design the menus | `disc_create`, `disc.options` | shown | |
| 182 | Try the menu with the remote | `disc.menu_preview` | partly | its list of buttons that cannot be reached was wrong. Since then corrected, which has only been tried by its test |
| 183 | Label and case of the disc | `covers.propose`, `covers.export` | shown | |
| 184 | Burn the disc | `burn.drives`, `burn.start` | not shown | no burner |
| 185 | Burn an ISO made before | `burn.start` | not shown | no burner |
| 186 | Cancel a burn | `burn.cancel` | not shown | no burner |

## Covers and photobook

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 187 | Propose a design and palettes | `covers.propose`, `covers.options` | shown | |
| 188 | Edit the design | `covers.edit`, `covers.pictures` | shown | |
| 189 | Export it | `covers.export` | shown | |
| 190 | Save it and open it again | `covers.save`, `covers.open` | shown | |
| 191 | Propose the photobook | `photobook.propose` | shown | |
| 192 | Change pages and photos | `photobook.edit` | shown | |
| 193 | Export the photobook | `photobook.export` | shown | |

## Queue and turning off

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 194 | Add jobs and see the queue | `job_status` | shown | |
| 195 | Pause, order, retry, clear | | screen | jobs go in order, and can be stopped |
| 196 | Turn off or suspend at the end | `power.when_done` | shown | asked for, and stopped before the end |
| 197 | Keep the computer awake | | screen | done by itself while a job runs |

## Extras and preferences

| | In Muninn | Actions | Result | |
|---|---|---|---|---|
| 198 | See which extras there are | `extras.list` | shown | |
| 199 | Download an extra | `extras.download` | not shown | nothing was downloaded |
| 200 | Take an extra out | `extras.remove` | not shown | nothing had been downloaded |
| 201 | Folder and free space | `extras.list` | partly | the space and the folder are told; the folder is changed in the app |
| 202 | Download the sound library | `extras.download` | not shown | nothing was downloaded |
| 203 | See the licences | `app.info` | shown | |
| 204 | Language | `app.set_language` | shown | |
| 205 | Light or dark, launcher, graphics, restart | | screen | the app only |
| 206 | Keyboard shortcuts and full screen | | screen | the app only |
