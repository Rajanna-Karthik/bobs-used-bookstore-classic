using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Bookstore.Domain.Books;
using Bookstore.Web.ViewModel;
using Bookstore.Web.ViewModel.Home;

namespace Bookstore.Web.Controllers
{
    [AllowAnonymous]
    public class HomeController : Controller
    {
        private readonly IBookService bookService;
        public HomeController(IBookService bookService)
        {
            this.bookService = bookService;
        }

        public async Task<ActionResult> Index()
        {
            var books = await bookService.ListBestSellingBooksAsync(4);
            return View(new HomeIndexViewModel(books));
        }

        public ActionResult Privacy()
        {
            return View();
        }

        public ActionResult Search()
        {
            return RedirectToAction("Index", "Search");
        }

        public ActionResult Cart()
        {
            return RedirectToAction("Index", "ShoppingCart");
        }

        public ActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id });
        }
    }
}
