using System.Collections.Generic;
using System.Web.Http;

namespace WebApiDemo.Controllers
{
    [RoutePrefix("api/patient")]
    public class PatientController : ApiController
    {
        private readonly PatientRepository _repo = new PatientRepository();

        [HttpGet]
        [Route("")]
        public IHttpActionResult List(string keyword)
        {
            List<PatientDto> list = _repo.Search(keyword);
            return Ok(list);
        }

        [HttpGet]
        [Route("{id:int}")]
        public IHttpActionResult Get(int id)
        {
            PatientDto dto = _repo.FindById(id);
            if (dto == null) return NotFound();
            return Ok(dto);
        }

        [HttpPost]
        [Route("")]
        public IHttpActionResult Create(PatientDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.Name))
                return BadRequest("姓名不能为空");

            int id = _repo.Insert(dto);
            return Ok(id);
        }
    }

    public class PatientDto
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string IdCard { get; set; }
        public string Phone { get; set; }
    }
}