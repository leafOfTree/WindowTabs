<script setup>
import { withBase } from 'vitepress'

defineProps({
  kind: { type: String, required: true },
  query: String,
  tabNames: Array,
  caption: { type: String, required: true }
})

const barPositions = [
  'translate(2 46) rotate(90) translate(0 -11)',
  'translate(17 31)',
  'translate(141 46) rotate(90)',
  'translate(17 134)'
]
</script>

<template>
  <figure class="guide-diagram">
    <svg viewBox="0 0 480 164" aria-hidden="true" fill="none" stroke-linecap="round" stroke-linejoin="round">
      <template v-if="kind === 'rename'">
        <g v-for="row in [0, 1]" :key="row" :transform="`translate(70 ${row ? 99 : 22})`">
          <rect class="window" y="27" width="340" height="18" rx="4"/>
          <g v-for="slot in [0, 1]" :key="slot" :transform="`translate(${slot * 164 + 6} 0)`">
            <rect class="tab" width="158" height="28" rx="5"/>
            <text x="79" y="19" text-anchor="middle" font-size="14" fill="var(--vp-c-text-1)">{{ tabNames[row ? slot + 1 : 0] }}</text>
          </g>
        </g>
        <path class="arrow" d="M240 72v16m-5-5 5 5 5-5"/>
      </template>
      <template v-else-if="kind === 'position'">
        <g v-for="(dock, i) in barPositions" :key="dock" :transform="`translate(${12 + i * 116} 15) scale(.77)`">
          <rect class="window" x="15" y="44" width="113" height="88" rx="6"/>
          <path class="detail" d="M16 63h111 M32 82h54 M32 93h72"/>
          <g :transform="dock">
            <rect class="selected" width="33" height="11" rx="3"/>
            <rect class="tab" x="36" width="33" height="11" rx="3"/>
          </g>
        </g>
      </template>
      <template v-else-if="['icons', 'colors', 'reveal'].includes(kind)">
        <g v-for="(after, i) in [false, true]" :key="i" :transform="`translate(${24 + i * 244} 0)`">
          <rect class="window" y="63" width="186" height="66" rx="5"/>
          <path class="detail" d="M1 80h184 M15 95h62 M15 106h89"/>
          <g v-if="kind !== 'reveal' || after">
            <g v-for="j in [0, 1]" :key="j" :transform="`translate(${4 + j * (kind === 'icons' && after ? 30 : 81)} 39)`">
              <rect :class="kind === 'colors' && !after ? 'color-fill' : 'tab'" :style="{'--sample-color': j ? 'var(--vp-c-green-1)' : 'var(--vp-c-brand-1)'}"
                :width="kind === 'icons' && after ? 27 : 78" height="23" rx="4"/>
              <path v-if="kind === 'colors' && after" :stroke="j ? 'var(--vp-c-green-1)' : 'var(--vp-c-brand-1)'" stroke-width="3" d="M2 21h74"/>
              <g class="app-mark" :class="{ inverse: kind === 'colors' && !after }">
                <path v-if="j === 0" d="M7 8h5l2 2h6v7H7z"/>
                <path v-else d="M9 6h8l3 3v9H9z M12 12h5 M12 15h4"/>
                <path v-if="kind !== 'icons' || !after" d="M28 12h34"/>
              </g>
            </g>
          </g>
          <g v-if="kind === 'reveal'">
            <path v-if="!after" class="arrow" d="M118 100V72m-5 5 5-5 5 5"/>
            <path class="pointer" :transform="after ? 'translate(118 62)' : 'translate(118 101)'" d="m0 0 3 16 4-5 6-1z"/>
          </g>
        </g>
        <path class="detail" d="M226 80h25m-6-6 6 6-6 6"/>
      </template>
      <template v-else-if="kind === 'stack'">
        <g v-for="(open, row) in [false, true]" :key="row" :transform="`translate(43 ${open ? 101 : 21})`">
          <rect class="window" y="29" width="394" height="22" rx="5"/>
          <g v-for="(letter, slot) in (open ? 'ABCD' : 'AD')" :key="letter"
             :transform="`translate(${slot ? 126 + (slot - 1) * 88 : 6} 0)`">
            <rect :class="slot ? 'tab' : 'preview'" :width="slot ? 84 : 116" height="30" rx="5"/>
            <text :x="slot ? 42 : 81" y="20" text-anchor="middle" class="sample" font-weight="600">{{ letter }}</text>
          </g>
          <g transform="translate(15 5)">
            <rect :class="open ? 'release' : 'selected'" width="40" height="20" rx="10"/>
            <path :class="open ? 'arrow' : 'on-selected'" :d="open ? 'M14 6l-4 4 4 4' : 'M10 6l4 4-4 4'"/>
            <text x="27" y="14.5" font-size="13" font-weight="700" text-anchor="middle"
                  :fill="open ? 'var(--vp-c-brand-1)' : 'var(--vp-c-bg)'">3</text>
          </g>
          <path v-if="open" class="arrow" d="M10 30h284"/>
          <path v-else class="pointer" d="m42 21 3 17 5-5 6-2z"/>
        </g>
        <path class="arrow" d="M78 75v18m-6-6 6 6 6-6"/>
      </template>
      <template v-else-if="kind === 'reorder' || kind === 'pin'">
        <g v-for="(order, row) in ['ABC', kind === 'pin' ? 'CAB' : 'ACB']" :key="row" :transform="`translate(62 ${row ? 104 : 38})`">
          <rect class="window" y="22" width="356" height="25" rx="4"/>
          <g v-for="(letter, slot) in order" :key="letter" :transform="`translate(${7 + slot * 114} 0)`">
            <rect :class="letter === 'C' ? 'selected' : 'tab'" width="110" height="23" rx="4"/>
            <text x="45" y="16" text-anchor="middle" font-size="14" font-weight="600"
              :fill="letter === 'C' ? 'var(--vp-c-bg)' : 'var(--vp-c-text-1)'">{{ letter }}</text>
            <g v-if="kind === 'pin' && row && letter === 'C'" transform="translate(87 11) rotate(35)">
              <path fill="var(--vp-c-bg)" d="M-4-6h8l-1 2v4l2 3h-10l2-3v-4z"/>
              <path class="on-selected" d="M0 3v4"/>
            </g>
          </g>
        </g>
        <template v-if="kind === 'reorder'">
          <path class="arrow" d="M347 32q0-13-13-13H199q-13 0-13 13m-5-5 5 5 5-5"/>
          <path class="pointer" d="m346 50 3 17 5-5 6-2z"/>
        </template>
      </template>
      <template v-else-if="kind === 'tray'">
        <rect class="window" x="48" y="105" width="384" height="37" rx="7"/>
        <rect class="preview" x="278" y="108" width="31" height="30" rx="4"/>
        <path class="detail" d="m287 125 6-6 6 6 M325 119h17 M325 128h11 M363 119h50 M371 128h42"/>
        <rect class="window" x="221" y="22" width="145" height="72" rx="9"/>
        <rect class="target" x="238" y="39" width="40" height="39" rx="6"/>
        <image :href="withBase('/windowtabs.svg')" x="245" y="46" width="26" height="25"/>
        <circle class="tab" cx="305" cy="59" r="9"/>
        <rect class="tab" x="332" y="51" width="15" height="15" rx="3"/>
        <path class="pointer" d="m291 122 3 16 4-5 6-1z"/>
      </template>
      <template v-else-if="kind === 'rule'">
        <g v-for="(name,i) in ['Atlas','Atlas','Notes']" :key="i" :transform="`translate(62 ${16+i*47})`">
          <rect class="window" width="110" height="35" rx="5"/>
          <path class="detail" d="M1 10h108"/>
          <text class="sample" direction="ltr" x="12" y="27">{{ name }}</text>
        </g>
        <path class="arrow" d="M181 34h32q10 0 10 10v6q0 9 10 9h43 M181 80h32q10 0 10-10v-7 M269 53l7 6-7 6"/>
        <rect class="window" x="289" y="54" width="129" height="63" rx="5"/>
        <rect class="selected" x="293" y="36" width="49" height="17" rx="3"/>
        <rect class="tab" x="345" y="36" width="49" height="17" rx="3"/>
        <path class="detail" d="M303 77h52 M303 89h76"/>
      </template>
      <g v-else-if="kind === 'find-window'" direction="ltr">
        <rect class="window" x="18" y="33" width="184" height="99" rx="7"/>
        <circle class="detail" cx="38" cy="54" r="6"/>
        <path class="detail" d="m43 59 5 5 M19 75h182"/>
        <text class="sample" x="116" y="60" text-anchor="middle">{{ query }}</text>
        <rect class="preview" x="27" y="85" width="166" height="33" rx="4"/>
        <text class="sample" x="110" y="106" text-anchor="middle">{{ query }}.txt</text>
        <rect class="tab" x="213" y="53" width="54" height="23" rx="4"/>
        <text class="sample" x="240" y="69" text-anchor="middle">Enter</text>
        <path class="arrow" d="M215 89h49m-7-6 7 6-7 6"/>
        <rect class="tab" x="294" y="26" width="147" height="92" rx="6"/>
        <rect class="window" x="310" y="43" width="152" height="97" rx="6"/>
        <text class="sample" x="386" y="64" text-anchor="middle">{{ query }}.txt</text>
        <path class="detail" d="M311 74h150 M325 92h70 M325 103h108 M325 114h90"/>
      </g>
      <template v-else-if="kind === 'search-scope'">
        <g v-for="(items, i) in ['AB','ABCD']" :key="items" :transform="`translate(${54+i*215} 14)`">
          <rect class="window" width="155" height="137" rx="7"/>
          <circle class="detail" cx="17" cy="16" r="5"/><path class="detail" d="m21 20 4 4 M34 17h62"/>
          <rect v-for="j in 2" :key="j" :class="j===i+1 ? 'selected' : 'tab'" :x="10+(j-1)*67" y="32" width="64" height="7" rx="3"/>
          <g v-for="(letter,j) in items" :key="letter" :transform="`translate(14 ${49+j*21})`">
            <text class="sample" direction="ltr" y="12">{{ letter }}</text><path class="detail" d="M20 7h79"/>
          </g>
        </g>
        <path class="arrow" d="M222 80h33m-7-7 7 7-7 7"/>
      </template>
      <template v-else-if="kind === 'workspace'">
        <g v-for="(scattered,i) in [false,true,false]" :key="i" :transform="`translate(${15+i*159} 39)`">
          <rect class="window" width="131" height="87" rx="5"/>
          <g v-for="(labels,j) in (scattered ? ['A','B','C'] : ['AB','C'])" :key="labels"
            :transform="`translate(${scattered ? [7,48,86][j] : [7,82][j]} ${scattered ? [12,40,19][j] : 14})`">
            <rect class="window" y="12" :width="labels.length===2 ? 68 : 38" :height="scattered ? 28 : 48" rx="3"/>
            <g v-for="(label,k) in labels" :key="label" :transform="`translate(${k*26} 0)`">
              <rect :class="label==='C' ? 'tab' : 'preview'" width="24" height="14" rx="3"/>
              <text x="12" y="11" text-anchor="middle" class="sample">{{ label }}</text>
            </g>
          </g>
        </g>
        <path class="detail" d="M150 82h17m-5-5 5 5-5 5 M309 82h17m-5-5 5 5-5 5"/>
      </template>
      <template v-else-if="kind === 'edit'">
        <g v-for="y in [22, 98]" :key="y" :transform="`translate(55 ${y})`">
          <rect class="window" width="370" height="44" rx="7"/>
          <rect class="tab" x="12" y="9" width="68" height="26" rx="4"/>
          <path class="detail" d="M27 22h37"/>
        </g>
        <rect class="selected" x="143" y="31" width="69" height="26" rx="4"/>
        <path class="on-selected" d="M159 44h36"/>
        <rect class="target" x="143" y="107" width="69" height="26" rx="4"/>
        <path class="arrow" d="M218 44h12q16 0 16 16v44q0 16-16 16h-12m6-6-6 6 6 6"/>
      </template>
      <template v-else-if="kind === 'merge-rows'">
        <g v-for="(tabs, row) in ['AB', 'CD']" :key="tabs" :transform="`translate(55 ${row ? 100 : 20})`">
          <rect :class="row ? 'preview' : 'window'" width="370" height="44" rx="7"/>
          <g v-for="(letter, i) in tabs" :key="letter" :transform="`translate(${12 + i * 74} 9)`">
            <rect class="tab" width="68" height="26" rx="4"/>
            <text x="34" y="18" text-anchor="middle" font-size="14" fill="var(--vp-c-text-1)">{{ letter }}</text>
          </g>
        </g>
        <circle class="release" cx="290" cy="41" r="9"/>
        <path class="pointer" d="m290 41 3 16 4-5 6-1z"/>
        <path class="arrow" stroke-dasharray="4 4" d="M297 59q1 17 26 21t25 31"/>
        <path class="arrow" d="m341 107 7 8 6-8"/>
      </template>
      <template v-else-if="kind === 'split-drop'">
        <g v-for="(expanded, i) in [false, true]" :key="i" :transform="`translate(${14 + i * 240} 0)`">
          <rect class="window" x="4" y="30" width="90" height="60" rx="5"/>
          <rect :class="expanded ? 'tab' : 'selected'" x="8" y="19" width="44" height="12" rx="3"/>
          <path class="detail" d="M15 46h24 M15 55h38"/>
          <rect class="window" x="64" y="56" width="142" height="87" rx="5"/>
          <path class="detail" d="M65 71h140 M77 88h36 M77 98h47"/>
          <template v-if="expanded">
            <rect class="preview" x="135" y="57" width="70" height="85" rx="3"/>
            <circle class="release" cx="198" cy="105" r="9"/>
          </template>
          <path v-else class="arrow" stroke-dasharray="4 4" d="M55 25C139 19 145 72 191 101"/>
          <path class="pointer" d="M198 105l3 15 4-5 6-1z"/>
        </g>
        <path class="detail" d="M228 81h16m-5-5 5 5-5 5"/>
      </template>
      <template v-else-if="kind === 'split'">
        <rect class="window" x="57" y="20" width="366" height="124" rx="7"/>
        <path class="detail" d="M58 43h364"/>
        <rect class="selected" x="68" y="27" width="55" height="10" rx="3"/>
        <rect class="tab" x="128" y="27" width="55" height="10" rx="3"/>
        <path class="detail" d="M76 69h87 M76 81h108 M76 93h62 M269 69h103 M269 81h72 M269 93h91"/>
        <path class="arrow" d="M234 45v96 M206 109h56 m-49-6-7 6 7 6 m42-12 7 6-7 6"/>
      </template>
    </svg>
    <figcaption>{{ caption }}</figcaption>
  </figure>
</template>

<style scoped>
.guide-diagram { margin: 24px 0; }
svg { display: block; width: 100%; max-height: 216px; background: var(--vp-c-bg-soft); border-radius: 12px; }
.window { fill: var(--vp-c-bg); stroke: var(--vp-c-text-3); }
.detail { stroke: var(--vp-c-text-3); stroke-width: 2; }
.tab { fill: var(--vp-c-default-3); stroke: var(--vp-c-text-3); }
.selected { fill: var(--vp-c-brand-1); }
.sample { fill: var(--vp-c-text-1); font-size: 13px; }
.color-fill { fill: var(--sample-color); }
.app-mark { stroke: var(--vp-c-text-1); stroke-width: 1.6; }
.app-mark.inverse { stroke: var(--vp-c-bg); }
.on-selected { stroke: var(--vp-c-bg); stroke-width: 2; }
.target { fill: var(--vp-c-brand-soft); stroke: var(--vp-c-brand-1); stroke-dasharray: 4 3; }
.arrow { stroke: var(--vp-c-brand-1); stroke-width: 2.5; }
.preview { fill: var(--vp-c-brand-soft); stroke: var(--vp-c-brand-1); stroke-width: 2; }
.release { stroke: var(--vp-c-brand-1); stroke-width: 2; }
.pointer { fill: var(--vp-c-text-1); stroke: var(--vp-c-bg); stroke-width: 1.4; }
figcaption { margin-block-start: 8px; color: var(--vp-c-text-2); font-size: 14px; line-height: 1.5; text-align: center; }
</style>
