// The search on the first page of the wiki. Without scripts the whole list stays in sight.
const find = document.getElementById("find");
if (find) {
  const found = document.getElementById("found");
  const items = [...document.querySelectorAll(".all li")];
  // People type the apostrophe in several ways.
  const plain = text => text.toLocaleLowerCase("uk").replace(/[’ʼ`]/g, "'").trim();
  const show = () => {
    const asked = plain(find.value);
    let count = 0;
    for (const item of items) {
      item.hidden = !plain(item.textContent).includes(asked);
      if (!item.hidden) count++;
    }
    found.textContent = !asked ? "" : count ? `Знайдено: ${count}` : "Такого немає. Спробуйте коротше слово, наприклад «ліс» замість «лісоруби».";
  };
  find.addEventListener("input", show);
  find.addEventListener("keydown", e => {
    const first = items.find(i => !i.hidden);
    if (e.key === "Enter" && find.value && first) location.href = first.querySelector("a").href;
  });
  show(); // the browser may bring back what was typed before
}
