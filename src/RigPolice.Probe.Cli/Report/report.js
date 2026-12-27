(function () {
  var find = document.getElementById('find');
  if (!find) return;
  var found = document.getElementById('found');
  var menus = Array.from(document.querySelectorAll('#all details')).map(function (menu) {
    var name = menu.querySelector('summary').firstChild.textContent.toLowerCase();
    return {
      element: menu,
      rows: Array.from(menu.querySelectorAll('tbody tr')).map(function (row) {
        var cells = Array.from(row.cells).map(function (cell) { return cell.textContent.toLowerCase(); });
        return { element: row, text: name + ' ' + cells.join(' ') };
      }),
    };
  });
  find.addEventListener('input', function () {
    var words = find.value.toLowerCase().split(' ').filter(Boolean);
    var total = 0;
    menus.forEach(function (menu) {
      var count = 0;
      menu.rows.forEach(function (row) {
        var matches = words.every(function (word) { return row.text.includes(word); });
        row.element.hidden = !matches;
        if (matches) count++;
      });
      menu.element.hidden = count === 0;
      menu.element.open = words.length !== 0;
      total += count;
    });
    found.textContent = words.length === 0 ? '' : 'Found: ' + total;
  });
})();
