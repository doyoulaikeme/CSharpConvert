using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace WpfDemo
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private string _name;
        private string _idCard;

        public string Name
        {
            get { return _name; }
            set { _name = value; OnPropertyChanged("Name"); }
        }

        public string IdCard
        {
            get { return _idCard; }
            set { _idCard = value; OnPropertyChanged("IdCard"); }
        }

        public ICommand SaveCommand { get; private set; }

        public MainViewModel()
        {
            SaveCommand = new RelayCommand(Save);
        }

        public void Save()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                MessageBox.Show("请填写姓名");
                return;
            }

            if (IdCard != null && IdCard.Length != 18)
            {
                MessageBox.Show("身份证号必须是 18 位");
                return;
            }

            PatientService service = new PatientService();
            service.Insert(new Patient { Name = Name, IdCard = IdCard });
            MessageBox.Show("保存成功");
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    public class Patient
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string IdCard { get; set; }
    }

    public class PatientService
    {
        public void Insert(Patient patient)
        {
            string sql = "INSERT INTO patient (name, id_card, created_at) VALUES (@name, @idCard, GETDATE())";
            // 实际项目里走 SqlConnection，这里只保留 SQL 供抽取
            Console.WriteLine(sql);
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action _action;
        public RelayCommand(Action action) { _action = action; }
        public bool CanExecute(object parameter) { return true; }
        public void Execute(object parameter) { _action(); }
        public event EventHandler CanExecuteChanged;
    }
}