<script setup>
import autoVideo from '../../../assets/media/auto-group-minimal-final.mp4'
import autoPoster from '../../../assets/media/auto-group-minimal-final-poster.png'
import paletteVideo from '../../../assets/media/command-palette.mp4'
import palettePoster from '../../../assets/media/command-palette-poster.jpg'
import dragVideo from '../../../assets/media/drag-group-notepad-rounded.mp4'
import dragPoster from '../../../assets/media/drag-group-notepad-rounded-poster.png'

defineProps({ kind: { type: String, required: true }, label: { type: String, required: true } })
const media = {
  drag: { video: dragVideo, poster: dragPoster, width: 1600 },
  'auto-group': { video: autoVideo, poster: autoPoster, width: 1200 },
  palette: { video: paletteVideo, poster: palettePoster, width: 1600 }
}
</script>

<template>
  <figure class="drag-demo">
    <video controls playsinline preload="metadata" :width="media[kind].width" height="800"
      :poster="media[kind].poster" :src="media[kind].video" :aria-label="label" />
    <figcaption>{{ label }}</figcaption>
  </figure>
</template>
