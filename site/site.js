// The page works without this file too: it only changes the season of the village and enlarges pictures.
const says = {
  spring: "Час сіяти. Насіння треба було приберегти ще взимку.",
  summer: "Хліб росте, дні довгі. Найкраща пора будувати й сушити ягоди.",
  autumn: "Хліб треба зібрати, поки не вдарив мороз. Незібране згниє в полі.",
  winter: "Поля сплять, вода замерзла. Село живе з того, що встигло запасти.",
  evening: "Стемніло, у хатах запалили світло. Дров має вистачити до ранку.",
};
const scene = document.querySelector(".scene");
const picture = view => {
  let img = scene.querySelector(`[data-view=${view}]`);
  if (!img) {
    img = new Image(1920, 1080);
    img.alt = "";
    img.dataset.view = view;
    img.src = `img/${view}.webp`;
    scene.append(img);
  }
  return img;
};
let wanted = "autumn";
for (const button of document.querySelectorAll(".tabs button")) {
  // Fetched when the pointer comes near, so the change itself is quick.
  button.addEventListener("pointerenter", () => picture(button.dataset.view));
  button.addEventListener("click", async () => {
    const view = wanted = button.dataset.view;
    for (const other of document.querySelectorAll(".tabs button")) other.setAttribute("aria-pressed", other === button);
    document.querySelector(".says").textContent = says[view];
    const img = picture(view);
    await img.decode().catch(() => {});
    if (view !== wanted) return; // another one was chosen meanwhile
    for (const other of scene.children) other.classList.toggle("on", other === img);
  });
}

const viewer = document.querySelector(".viewer");
for (const link of document.querySelectorAll(".shot")) {
  link.addEventListener("click", event => {
    if (event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    const [large, small] = [viewer.querySelector("img"), link.querySelector("img")];
    [large.src, large.alt] = [link.href, small.alt];
    viewer.showModal();
  });
}
viewer.addEventListener("click", event => { if (event.target !== viewer.querySelector("img")) viewer.close(); });
