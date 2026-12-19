'use strict'
const glyphs={
  game:'M7 6h10c3.8 0 4 3.9 5 10.1.5 3.7-2 4.2-4 2.1L15.7 16H8.3L6 18.2c-2 2.1-4.5 1.6-4-2.1C3 9.9 3.2 6 7 6ZM6 11h4M8 9v4M15 11.8h.2m2.5-2h.2',
  picture:'M4 3h16q2 0 2 2v14q0 2-2 2H4q-2 0-2-2V5q0-2 2-2ZM2 17l6-6 4 4 3-3 7 7M17 7a1.5 1.5 0 1 1-3 0 1.5 1.5 0 1 1 3 0Z',
  home:'M4 3h5a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1Zm11 0h5a1 1 0 0 1 1 1v3a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1ZM4 15h5a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1Zm11-3h5a1 1 0 0 1 1 1v7a1 1 0 0 1-1 1h-5a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1Z',
  performance:'M2 13h4.5l3.2-9.8 4.2 17.6L17 11h5',
  disk:'M3 14l2-9a2 2 0 0 1 2-1.5h10A2 2 0 0 1 19 5l2 9M5 13h14a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2Zm2 3.5h.2m3 0h.2',
  files:'M3 18V6a2 2 0 0 1 2-2h4l2.3 2.6H19a2 2 0 0 1 2 2V18a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Zm0-7h18',
  workspace:'m12 3 10 5-10 5L2 8Zm-10 9 10 5 10-5M2 16l10 5 10-5',
  clipboard:'M8 5H6a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-2M9 3h6a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1ZM8 12h8m-8 4h5',
  settings:'m10 2-1 2.3-2 .9-2.3-.8-2.1 3.7L4 10v4l-1.4 1.9 2.1 3.7L7 18.8l2 .9 1 2.3h4l1-2.3 2-.9 2.3.8 2.1-3.7L20 14v-4l1.4-1.9-2.1-3.7-2.3.8-2-.9L14 2ZM15.4 12a3.4 3.4 0 1 1-6.8 0 3.4 3.4 0 0 1 6.8 0Z',
  screen:'M5 4h14q2 0 2 2v10q0 2-2 2H5q-2 0-2-2V6q0-2 2-2ZM8 21h8m-4-3v3',
  right:'m9 5 7 7-7 7',left:'m15 5-7 7 7 7', down:'m5 9 7 7 7-7',arrow:'M4 12h15m-6-6 6 6-6 6',
  min:'M5 12h14',max:'M5 5h14v14H5Z',restore:'M4 8h12v12H4ZM8 8V4h12v12h-4',close:'m5 5 14 14M5 19 19 5',
  moon:'M21.3 13.1A9.5 9.5 0 0 1 10.9 2.7a9.5 9.5 0 1 0 10.4 10.4Z',
  sun:'M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.6 1.6m10.8 10.8L19 19M5 19l1.6-1.6M17.4 6.6 19 5M16.4 12a4.4 4.4 0 1 1-8.8 0 4.4 4.4 0 1 1 8.8 0Z',
  side:'M5 4h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V6q0-2 2-2ZM9 4v16',
  pin:'M5 3h14l-3 4v5l3 3H5l3-3V7ZM12 15v6',
  camera:'M8 6 10 3h4l2 3h3q2 0 2 2v10q0 2-2 2H5q-2 0-2-2V8q0-2 2-2ZM16 13a4 4 0 1 1-8 0 4 4 0 1 1 8 0Z',
  play:'M8 4v16l12-8Z',back:'M5 5v6h6M5 11a8 8 0 1 1 2 7m5-10v5l3 2',
  clock:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0ZM12 7v5l3 2',
  cloud:'M7 18h11a4 4 0 1 0-1-7.9 6 6 0 0 0-11.8-.6A4.4 4.4 0 0 0 7 18Z',
  upload:'M12 16V3m-5 5 5-5 5 5M3 15v4a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-4',
  copy:'M10 9h9q2 0 2 2v8q0 2-2 2h-9q-2 0-2-2v-8q0-2 2-2ZM15 5V4q0-1-2-1H5Q3 3 3 5v9q0 2 2 2',
  plus:'M5 12h14M12 5v14',check:'m5 12 4 4L19 6',
  refresh:'M21 4v6h-6M3 20v-6h6M4 9a8.5 8.5 0 0 1 16-1l1 2M3 14l1 2a8.5 8.5 0 0 0 16-1',
  file:'M5 4q0-2 2-2h7l5 5v13q0 2-2 2H7q-2 0-2-2ZM13 2v6h6M9 13h6m-6 4h4',
  island:'M7 7h10a5 5 0 0 1 0 10H7A5 5 0 0 1 7 7Zm0 5h.1m7 0h3',
  upRight:'M6 18 18 6M7 6h11v11',grid:'M3 5h18v14H3ZM12 5v14M12 12h9',
  zip:'M4 3h16v5H4ZM5 8v12h14V8m-9 4h4',
  info:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0ZM12 11v5m0-9v.2',
  spark:'M12 2q1 9 10 10-9 1-10 10Q11 13 2 12q9-1 10-10Z'
}
glyphs.folder=glyphs.files
Object.assign(glyphs,{
  timer:'M9 2H15 M12 2V5 M19 5L17 7 M12 9V14L15 16 M20 13A8 8 0 1 1 4 13A8 8 0 1 1 20 13',
  music:'M9 17V5L20 3V15M9 9L20 7M9 17A3.3 3 0 1 1 2.4 17A3.3 3 0 1 1 9 17M20 15A3.3 3 0 1 1 13.4 15A3.3 3 0 1 1 20 15',
  pause:'M8 5V19M16 5V19',stop:'M6 6H18V18H6Z',next:'M4 5L15 12L4 19Z M19 5V19',prev:'M20 5L9 12L20 19Z M5 5V19',
  up:'M5 15L12 8L19 15',shine:'M12 3C11 10 10 11 3 12Q11 13 12 21Q13 13 21 12Q13 11 12 3'
})
function ic(name,size=19){
  return '<svg aria-hidden="true" width="'+size+'" height="'+size+'" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="'+(glyphs[name]||glyphs.info)+'"/></svg>'
}
function tile(name){
  const pics={
    files:'<path d="M3 11q0-4 4-4h10l5 5h15q4 0 4 4v17q0 4-4 4H7q-4 0-4-4Z" fill="#4494ef"/><rect x="7" y="14" height="18" width="30" rx="2" fill="#dcfaff"/><path d="M3 21Q3 17 7 17h30q5 0 4.5 4L40 34q-.4 4-5 4H9q-4 0-4.5-4Z" fill="url(#grad-files)"/>',
    workspace:'<path d="m3 28 19-10 19 10-19 11Z" fill="#8251ed"/><path d="m3 22 19-10 19 10-19 11Z" fill="#a38aff" stroke="#c1b7ff"/><path d="M4 14 20 5q2-1 4 0l16 9q2 1 0 2.5l-16 9q-2 1-4 0l-16-9q-2-1.5 0-2.5Z" fill="url(#grad-workspace)" stroke="#d9d0ff"/>',
    clipboard:'<rect x="7" y="6" width="30" height="34" rx="6" fill="url(#grad-clipboard)"/><rect x="14" y="3.5" width="16" height="8" rx="3" fill="#b9ffea"/><path d="M15 19h14m-14 6h14m-14 6h8" fill="none" stroke="#eaffff" stroke-width="2.6" stroke-linecap="round"/>',
    performance:'<rect x="3" y="6" width="38" height="32" rx="10" fill="url(#grad-performance)"/><path d="M9 23h7l4-9 5 16 4-10 2 3h4" stroke="white" stroke-width="2.7" fill="none" stroke-linejoin="round" stroke-linecap="round"/>'
  }
  const tones={files:['#86dcff','#2a7cff'],workspace:['#eedcff','#9276fa'],clipboard:['#76f2cd','#0eac94'],performance:['#ffbd85','#f16e63']}[name]
  return '<svg viewBox="0 0 44 44" width="40" height="40" class="tile-icon" aria-hidden="true"><defs><linearGradient x1=".25" x2=".65" y1="0" y2="1" id="grad-'+name+'"><stop stop-color="'+tones[0]+'"/><stop offset="1" stop-color="'+tones[1]+'"/></linearGradient></defs>'+pics[name]+'</svg>'
}
