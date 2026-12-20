const playIcon = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M10.1 5.9 18.3 11.2Q19.5 12 18.3 12.8L10.1 18.1Q8.5 19.1 8.5 17.2V6.8Q8.5 4.9 10.1 5.9Z" fill="currentColor"/></svg>';
const pauseIcon = '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="7" y="5" width="3.5" height="14" rx="1.5" fill="currentColor"/><rect x="14" y="5" width="3.5" height="14" rx="1.5" fill="currentColor"/></svg>';
const clock = seconds => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;
function createPlayer(video, number, withAudio = false) {
  const player = document.createElement('div');
  player.className = 'media-player';
  if (video.parentNode) video.before(player);
  player.append(video);
  video.controls = false;
  video.preload = 'metadata';
  video.tabIndex = 0;
  const controls = document.createElement('div');
  controls.className = 'media-controls';
  controls.innerHTML = `<button class="media-toggle" type="button" aria-label="Play video ${number}">${playIcon}</button><input class="media-seek" type="range" min="0" max="100" step="0.01" value="0" aria-label="Seek video ${number}" disabled><button class="media-fullscreen" type="button" aria-label="Fullscreen video ${number}"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M8 4H6a2 2 0 0 0-2 2v2m12-4h2a2 2 0 0 1 2 2v2M4 16v2a2 2 0 0 0 2 2h2m12-4v2a2 2 0 0 1-2 2h-2"/></svg></button>`;
  player.append(controls);
  const time = document.createElement('span');
  time.className = 'media-time';
  time.setAttribute('aria-hidden', 'true');
  const toggle = controls.querySelector('.media-toggle');
  const seek = controls.querySelector('.media-seek');
  const fullscreen = controls.querySelector('.media-fullscreen');
  const label = key => translate(key).replace('{n}', number);
  seek.after(time);
  addSeekPreview(seek, controls);
  if (withAudio) addVolumeControls(video, fullscreen);

  function updateLabels() {
    toggle.setAttribute('aria-label', label(video.paused ? (video.ended ? 'Replay video {n}' : 'Play video {n}') : 'Pause video {n}'));
    seek.setAttribute('aria-label', label('Seek within video {n}'));
    fullscreen.setAttribute('aria-label', label(document.fullscreenElement === player ? 'Exit fullscreen for video {n}' : 'Show video {n} in fullscreen'));
  }
  function updateProgress() {
    const duration = Number.isFinite(video.duration) ? video.duration : 0;
    seek.disabled = !duration;
    seek.max = duration || 100;
    seek.value = video.currentTime;
    seek.style.setProperty('--played', `${duration ? video.currentTime / duration * 100 : 0}%`);
    const text = `${clock(video.currentTime)} / ${clock(duration)}`;
    if (time.textContent !== text) {
      time.textContent = text;
      seek.setAttribute('aria-valuetext', text);
    }
  }
  function update() {
    toggle.innerHTML = video.paused ? playIcon : pauseIcon;
    updateLabels();
    updateProgress();
  }
  function togglePlayback() {
    if (video.paused) video.play().catch(update);
    else video.pause();
  }
  toggle.addEventListener('click', togglePlayback);
  video.addEventListener('click', togglePlayback);
  video.addEventListener('keydown', event => {
    if (event.key === ' ' || event.key === 'Enter') {
      event.preventDefault();
      if (!event.repeat) togglePlayback();
    }
  });
  seek.addEventListener('input', () => { video.currentTime = Number(seek.value); updateProgress(); });
  ['play', 'pause', 'ended', 'emptied'].forEach(event => video.addEventListener(event, update));
  ['timeupdate', 'durationchange', 'seeked'].forEach(event => video.addEventListener(event, updateProgress));
  document.addEventListener('site-languagechange', updateLabels);
  document.addEventListener('fullscreenchange', updateLabels);
  fullscreen.hidden = !document.fullscreenEnabled && !video.webkitEnterFullscreen;
  fullscreen.addEventListener('click', async () => {
    try {
      if (document.fullscreenElement === player) await document.exitFullscreen();
      else if (document.fullscreenEnabled) await player.requestFullscreen();
      else video.webkitEnterFullscreen();
    } catch { /* Leave the inline player available if fullscreen is unavailable. */ }
  });
  update();
  return player;
}

function addSeekPreview(seek, controls) {
  const preview = document.createElement('span');
  preview.className = 'media-preview';
  preview.setAttribute('aria-hidden', 'true');
  preview.hidden = true;
  controls.append(preview);

  function show(event) {
    if (seek.disabled) return;
    const rect = seek.getBoundingClientRect();
    // The range thumb stops half a thumb-width inside each end.
    const radius = parseFloat(getComputedStyle(seek).getPropertyValue('--thumb-size')) / 2;
    const travel = rect.width - 2 * radius;
    if (travel <= 0) return;
    const x = Math.max(0, Math.min(travel, event.clientX - rect.left - radius));
    preview.textContent = clock(x / travel * Number(seek.max));
    preview.style.left = (rect.left - controls.getBoundingClientRect().left + radius + x) + 'px';
    preview.hidden = false;
  }
  const hide = () => { preview.hidden = true; };
  for (const type of ['pointerenter', 'pointermove', 'pointerdown']) seek.addEventListener(type, show);
  seek.addEventListener('pointerleave', hide);
  seek.addEventListener('pointercancel', hide);
  seek.addEventListener('pointerup', event => {
    if (event.pointerType !== 'mouse' || !seek.matches(':hover')) hide();
  });
  document.addEventListener('fullscreenchange', hide);
  document.addEventListener('site-languagechange', hide);
}

function addVolumeControls(video, fullscreen) {
  const sound = document.createElement('div');
  sound.className = 'media-sound';
  const panel = document.createElement('div');
  panel.className = 'media-volume-panel';
  panel.hidden = true;
  const mute = document.createElement('button');
  mute.type = 'button';
  mute.className = 'media-mute';
  mute.innerHTML = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
    <path d="M3 9h4l5-4v14l-5-4H3z"/>
    <path class="sound-on" d="M16 8a6 6 0 0 1 0 8m3-11a10 10 0 0 1 0 14"/>
    <path class="sound-off" d="m16 9 6 6m0-6-6 6"/>
  </svg>`;
  const volume = document.createElement('input');
  volume.className = 'media-seek media-volume';
  volume.type = 'range';
  volume.min = 0;
  volume.max = 1;
  volume.step = 0.01;
  panel.append(volume);
  sound.append(mute, panel);
  fullscreen.before(sound);
  let closeTimer;
  function showVolume(open) {
    clearTimeout(closeTimer);
    panel.hidden = !open;
    mute.setAttribute('aria-expanded', String(open));
  }
  showVolume(false);
  sound.addEventListener('pointerenter', event => {
    if (event.pointerType === 'mouse' && !video.muted) showVolume(true);
  });
  sound.addEventListener('pointerleave', event => {
    if (event.pointerType === 'mouse' && !event.buttons && !volume.matches(':focus-visible')) {
      closeTimer = setTimeout(() => showVolume(false), 220);
    }
  });
  sound.addEventListener('focusin', event => {
    if (!video.muted && event.target.matches(':focus-visible')) showVolume(true);
  });
  sound.addEventListener('focusout', event => {
    if (!sound.contains(event.relatedTarget)) showVolume(false);
  });
  document.addEventListener('pointerdown', event => {
    if (!panel.hidden && !sound.contains(event.target)) showVolume(false);
  });
  sound.addEventListener('keydown', event => {
    if (event.key === 'Escape' && !panel.hidden) {
      mute.focus({preventScroll: true});
      showVolume(false);
    }
  });
  function updateVolume() {
    const silent = video.muted || video.volume === 0;
    mute.setAttribute('aria-pressed', String(silent));
    mute.setAttribute('aria-label', translate('Mute'));
    volume.setAttribute('aria-label', translate('Volume'));
    volume.value = silent ? 0 : video.volume;
    const percent = Math.round(volume.value * 100) + '%';
    volume.style.setProperty('--played', percent);
    volume.setAttribute('aria-valuetext', percent);
  }
  mute.addEventListener('click', () => {
    if (video.volume === 0) {
      video.volume = 0.5;
      video.muted = false;
    } else video.muted = !video.muted;
    showVolume(!video.muted);
  });
  volume.addEventListener('input', () => {
    video.volume = Number(volume.value);
    video.muted = false;
  });
  video.addEventListener('volumechange', updateVolume);
  document.addEventListener('site-languagechange', updateVolume);
  updateVolume();
}

// Only the main tour has audio. Keep the short demos silent and their controls compact.
document.querySelectorAll('video').forEach((video, index) => createPlayer(video, index + 2));

document.addEventListener('play', event => {
  if (event.target instanceof HTMLVideoElement) {
    document.querySelectorAll('video').forEach(other => { if (other !== event.target) other.pause(); });
  }
}, true);

const tourCover = document.querySelector('.tour-cover');
const englishTour = tourCover.href;
// All language editions share the same timeline and audio.
const tourVideo = document.createElement('video');
tourVideo.muted = true;
tourVideo.playsInline = true;
tourVideo.ariaLabel = 'WindowTabs';
tourVideo.poster = tourCover.querySelector('img').src;

const tourPlayer = createPlayer(tourVideo, 1, true);

// Let the paused player read through the opening seconds without requesting
// preload="auto", which can download the entire demo on a fast connection.
function primeTour() {
  if (!tourCover.isConnected || tourVideo.src === tourCover.href || document.hidden ||
      navigator.connection?.saveData ||
      matchMedia('(prefers-reduced-data: reduce)').matches) return;
  tourVideo.onloadedmetadata = () => {
    tourVideo.onseeked = () => {
      tourVideo.onseeked = null;
      tourVideo.currentTime = 0;
    };
    // Seek while the poster is still visible, then rewind for the first click.
    tourVideo.currentTime = 3;
  };
  tourVideo.src = tourCover.href;
}

function scheduleTour() {
  if (document.readyState !== 'complete' || !tourCover.isConnected) return;
  if ('requestIdleCallback' in window) window.requestIdleCallback(primeTour, {timeout: 1500});
  else setTimeout(primeTour, 0);
}

function loadTour(url, position, play) {
  tourVideo.onloadedmetadata = tourVideo.onseeked = null;
  const speed = tourVideo.playbackRate;
  tourVideo.onerror = () => {
    if (url !== englishTour) {
      loadTour(englishTour, position, play);
    } else {
      tourPlayer.replaceWith(tourCover);
    }
  };
  if (tourVideo.src !== url || tourVideo.error) tourVideo.src = url;
  tourVideo.playbackRate = speed;
  if (position || tourVideo.currentTime) tourVideo.currentTime = position;
  if (play) tourVideo.play().catch(() => { /* Keep the play button available. */ });
}

function syncTourLanguage() {
  const code = matchLanguage(document.documentElement.lang) || 'en';
  const url = new URL(code + '.mp4', englishTour).href;
  if (tourCover.href === url) return;
  tourCover.href = url;
  if (tourVideo.isConnected && tourVideo.src !== url) {
    loadTour(url, tourVideo.currentTime, !tourVideo.paused);
  } else if (tourCover.isConnected) {
    scheduleTour();
  }
}

syncTourLanguage();
window.addEventListener('load', scheduleTour, {once: true});
document.addEventListener('site-languagechange', syncTourLanguage);
document.addEventListener('keydown', event => {
  if (event.key !== ' ' || event.defaultPrevented || event.isComposing ||
      event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || !tourCover.isConnected) return;
  // Allow Space on arrival without stealing focus or page scrolling further down.
  if (event.target !== tourCover) {
    if (event.target !== document.body || window.scrollY > 0) return;
    const cover = tourCover.getBoundingClientRect();
    if (!cover.height || cover.top + cover.height / 2 > window.innerHeight) return;
  }
  event.preventDefault();
  if (!event.repeat) tourCover.click();
});
tourCover.addEventListener('click', event => {
  if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  tourCover.replaceWith(tourPlayer);
  loadTour(tourCover.href, 0, true);
  tourVideo.focus({preventScroll: true});
});
